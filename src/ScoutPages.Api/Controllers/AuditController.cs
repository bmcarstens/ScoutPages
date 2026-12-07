using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// The audit log (System > Logs). A System Manager reads their own unit's entries. In a multi-unit deployment the
/// System Admin unit's System Managers read every unit's, and can narrow them to one unit. Not while emulating.
/// </summary>
[Authorize, Route("api/audit")]
public class AuditController(AppDbContext db, AppSettings settings, OrgDirectory orgs, Audit audit) : ApiControllerBase
{
    public const int MaxPage = 200, MaxCsvRows = 100_000;

    private bool IsSm => Me.Has(SystemRoles.SystemManager) && Me.EmulatedBy == null;
    /// <summary>Reads every unit's entries: the System Admin unit's System Managers (multi-unit deployments).</summary>
    private bool AllUnits => IsSm && settings.MultiUnit && Tenant.Org?.IsSystemAdmin == true;

    /// <summary>Filters for the list and the CSV. unitId only counts for the System Admin unit's System Managers.</summary>
    public record Filter(string? Q, string? Action, int? UserId, DateTime? From, DateTime? To, int? UnitId);

    private IQueryable<AuditLog> Query(Filter f)
    {
        var q = AllUnits ? db.AuditLogs.IgnoreQueryFilters([QueryFilters.Tenant]) : db.AuditLogs.AsQueryable();
        if (AllUnits && f.UnitId is { } unit) q = q.Where(a => a.OrganizationId == unit);
        if (!string.IsNullOrWhiteSpace(f.Action)) q = q.Where(a => a.Action == f.Action);
        if (f.UserId is { } user) q = q.Where(a => a.UserId == user);
        if (f.From is { } from) q = q.Where(a => a.At >= from);
        if (f.To is { } to) q = q.Where(a => a.At < to);
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var text = f.Q.Trim();
            q = q.Where(a => a.Action.Contains(text) || (a.Detail != null && a.Detail.Contains(text))
                             || (a.EntityType != null && a.EntityType.Contains(text)) || (a.IpAddress != null && a.IpAddress.Contains(text)));
        }
        return q.AsNoTracking();
    }

    private record Row(long Id, DateTime At, int UnitId, string? Unit, int? UserId, string? User, string Action, string? EntityType,
        int? EntityId, string? Detail, string? IpAddress);

    /// <summary>Entries with the member's name and (across units) the unit's, newest first.</summary>
    private async Task<List<Row>> RowsAsync(IQueryable<AuditLog> q)
    {
        var list = await q.ToListAsync();
        var ids = list.Where(a => a.UserId != null).Select(a => a.UserId!.Value).Distinct().ToList();
        // Members can belong to another unit (cross-unit sign-in is logged in both), so names are looked up in any unit.
        var names = await db.Users.IgnoreQueryFilters([QueryFilters.Tenant, QueryFilters.SoftDelete]).Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        return list.Select(a => new Row(a.Id, a.At, a.OrganizationId, orgs.ById(a.OrganizationId)?.Name, a.UserId,
            a.UserId is { } u ? names.GetValueOrDefault(u) : null, a.Action, a.EntityType, a.EntityId, a.Detail, a.IpAddress)).ToList();
    }

    /// <summary>System Manager: a page of entries, newest first, with the total that match.</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Filter f, [FromQuery] int skip = 0, [FromQuery] int take = 50)
    {
        if (!IsSm) return Forbidden("Only System Managers can read the logs.");
        var q = Query(f);
        var total = await q.CountAsync();
        var rows = await RowsAsync(q.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, MaxPage)));
        return Ok(new { total, allUnits = AllUnits, rows });
    }

    /// <summary>System Manager: what can be filtered on: the actions logged, and (across units) the units.</summary>
    [HttpGet("filters")]
    public async Task<IActionResult> Filters()
    {
        if (!IsSm) return Forbidden("Only System Managers can read the logs.");
        var q = AllUnits ? db.AuditLogs.IgnoreQueryFilters([QueryFilters.Tenant]) : db.AuditLogs.AsQueryable();
        var actions = await q.Select(a => a.Action).Distinct().OrderBy(a => a).ToListAsync();
        return Ok(new
        {
            allUnits = AllUnits, actions,
            units = AllUnits ? orgs.All.OrderBy(o => o.IsSystemAdmin ? 0 : 1).ThenBy(o => o.Name).Select(o => new { o.Id, o.Name, o.Slug }) : null,
        });
    }

    /// <summary>System Manager: the matching entries as CSV (oldest first, up to 100,000). The download is itself logged.</summary>
    [HttpGet("csv")]
    public async Task<IActionResult> Csv([FromQuery] Filter f)
    {
        if (!IsSm) return Forbidden("Only System Managers can download the logs.");
        var rows = await RowsAsync(Query(f).OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(MaxCsvRows));
        rows.Reverse();
        var sb = new StringBuilder();
        var all = AllUnits;
        sb.Append(all ? "Time (UTC),Unit,Member ID,Member,Action,Item type,Item ID,Detail,IP address\r\n"
                      : "Time (UTC),Member ID,Member,Action,Item type,Item ID,Detail,IP address\r\n");
        foreach (var r in rows)
        {
            var cells = new List<string?> { r.At.ToString("yyyy-MM-dd HH:mm:ss") };
            if (all) cells.Add(r.Unit ?? r.UnitId.ToString());
            cells.AddRange([r.UserId?.ToString(), r.User, r.Action, r.EntityType, r.EntityId?.ToString(), r.Detail, r.IpAddress]);
            sb.Append(string.Join(",", cells.Select(Cell))).Append("\r\n");
        }
        await audit.LogAsync("AuditLogDownloaded", detail: $"{rows.Count} entries{(all ? f.UnitId is { } u ? $", unit {u}" : ", all units" : "")}");
        var name = all ? (f.UnitId is { } id ? orgs.ById(id)?.Slug ?? "unit" : "all-units") : Tenant.Require.Slug;
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv",
            $"audit-log-{name}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    /// <summary>A CSV cell. Text that a spreadsheet would run as a formula (=, +, -, @) is prefixed with an apostrophe.</summary>
    private static string Cell(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }
}

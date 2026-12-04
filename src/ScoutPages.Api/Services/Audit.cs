using ScoutPages.Core.Entities;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

public class Audit(AppDbContext db, CurrentUser cu, IHttpContextAccessor http)
{
    /// <summary>Adds an audit row and saves immediately (so it's recorded even if the caller fails later).</summary>
    public async Task LogAsync(string action, string? entityType = null, int? entityId = null, string? detail = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserId = cu.IsAuthenticated ? cu.Id : null,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            // Actions taken while emulating are attributed to the member, with the System Manager noted.
            Detail = cu.EmulatedBy == null ? detail : $"[emulated by user {cu.EmulatedBy.Id}] {detail}".TrimEnd(),
            IpAddress = http.HttpContext?.Connection.RemoteIpAddress?.ToString()
        });
        await db.SaveChangesAsync();
    }
}

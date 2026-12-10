using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Interfaces;
using ScoutPages.Infrastructure.Data;
using ScoutPages.Infrastructure.Storage;

namespace ScoutPages.Api.Services;

/// <summary>
/// Deletes a whole unit (System > Tools > Delete site, multi-unit deployments): every row that belongs to it (every
/// table with an OrganizationId, worked out from the database model so tables added later are included), the rows of
/// other tables that point at them (sign-in logins, tokens and claims), the unit itself and its stored files
/// ("{organization id}/"). One transaction for the database; files go after it, and a file that can't be deleted is
/// only left behind.
/// </summary>
public class UnitDeletion(AppDbContext db, IBlobStore blobs, OrgDirectory orgs, ILogger<UnitDeletion> log)
{
    public record Result(int Rows, int Files, int FilesFailed);

    private sealed record Table(string Name, string? Schema, List<IEntityType> Types)
    {
        public StoreObjectIdentifier Id => StoreObjectIdentifier.Table(Name, Schema);
        public IEnumerable<IForeignKey> ForeignKeys => Types.SelectMany(t => t.GetForeignKeys()).Distinct();
    }

    public async Task<Result> DeleteAsync(int organizationId, CancellationToken ct = default)
    {
        var sql = db.GetService<ISqlGenerationHelper>();
        var tables = db.Model.GetEntityTypes().Where(e => !e.IsOwned() && e.GetTableName() != null)
            .GroupBy(e => (e.GetTableName()!, e.GetSchema()))
            .Select(g => new Table(g.Key.Item1, g.Key.Item2, g.ToList())).ToList();
        var orgTable = tables.Single(t => t.Types.Any(e => e.ClrType == typeof(Organization)));
        bool Scoped(Table t) => t.Types.Any(e => typeof(IOrgScoped).IsAssignableFrom(e.ClrType));
        Table TableOf(IEntityType e) => tables.Single(t => t.Types.Contains(e));
        var scoped = tables.Where(Scoped).ToList();
        string Q(Table t) => sql.DelimitIdentifier(t.Name, t.Schema);
        string C(Table t, IProperty p) => sql.DelimitIdentifier(p.GetColumnName(t.Id) ?? throw new InvalidOperationException($"{p.Name} has no column in {t.Name}"));
        string OrgColumn(Table t) => C(t, t.Types.Select(e => e.FindProperty(nameof(IOrgScoped.OrganizationId))).First(p => p != null)!);

        var rows = 0;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            rows = 0;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // 1. Rows of other tables that point at the unit's rows (sign-in logins, tokens, claims).
            foreach (var t in tables.Where(t => !Scoped(t) && t != orgTable))
                foreach (var fk in t.ForeignKeys.Where(fk => fk.Properties.Count == 1))
                {
                    var principal = TableOf(fk.PrincipalEntityType);
                    var col = C(t, fk.Properties[0]);
                    if (principal == orgTable)
                        rows += await db.Database.ExecuteSqlRawAsync($"DELETE FROM {Q(t)} WHERE {col} = {{0}}", [organizationId], ct);
                    else if (Scoped(principal))
                        rows += await db.Database.ExecuteSqlRawAsync(
                            $"DELETE FROM {Q(t)} WHERE {col} IN (SELECT {C(principal, fk.PrincipalKey.Properties[0])} FROM {Q(principal)} WHERE {OrgColumn(principal)} = {{0}})",
                            [organizationId], ct);
                }
            // 2. Optional links between the unit's rows (a member's photo, primary contact…), so nothing points back.
            foreach (var t in scoped)
            {
                var nullable = t.ForeignKeys.Where(fk => fk.PrincipalEntityType.ClrType != typeof(Organization) && fk.Properties.All(p => p.IsNullable))
                    .SelectMany(fk => fk.Properties).Select(p => C(t, p)).Distinct().ToList();
                if (nullable.Count > 0)
                    await db.Database.ExecuteSqlRawAsync(
                        $"UPDATE {Q(t)} SET {string.Join(", ", nullable.Select(c => $"{c} = NULL"))} WHERE {OrgColumn(t)} = {{0}}", [organizationId], ct);
            }
            // 3. The unit's rows, each table after every table whose rows need it.
            var left = scoped.ToList();
            while (left.Count > 0)
            {
                bool Needed(Table t) => left.Any(o => o != t && o.ForeignKeys.Any(fk => !fk.Properties.All(p => p.IsNullable) && TableOf(fk.PrincipalEntityType) == t));
                var next = left.Where(t => !Needed(t)).ToList();
                if (next.Count == 0) throw new InvalidOperationException("The unit's tables need each other: " + string.Join(", ", left.Select(t => t.Name)));
                foreach (var t in next)
                {
                    rows += await db.Database.ExecuteSqlRawAsync($"DELETE FROM {Q(t)} WHERE {OrgColumn(t)} = {{0}}", [organizationId], ct);
                    left.Remove(t);
                }
            }
            var idColumn = C(orgTable, orgTable.Types[0].FindPrimaryKey()!.Properties[0]);
            rows += await db.Database.ExecuteSqlRawAsync($"DELETE FROM {Q(orgTable)} WHERE {idColumn} = {{0}}", [organizationId], ct);
            await tx.CommitAsync(ct);
        });
        db.ChangeTracker.Clear();
        await orgs.ReloadAsync(ct);

        int files = 0, failed = 0;
        foreach (var path in await blobs.ListAsync(DocumentStorage.UnitFolder(organizationId), ct))
        {
            try { await blobs.DeleteAsync(path, ct); files++; }
            catch (Exception ex) { failed++; log.LogWarning(ex, "Deleting unit {Id}: couldn't delete stored file {Path}", organizationId, path); }
        }
        return new Result(rows, files, failed);
    }
}

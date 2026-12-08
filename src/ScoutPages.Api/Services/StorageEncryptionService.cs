using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Interfaces;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Encrypts documents that were stored before encryption was on (channel and event message attachments, health forms,
/// photos, library files). Each file is stored again encrypted, the document records are pointed at the new copy, and
/// then the plain copy is deleted. Runs once at startup, unit by unit, a few files at a time.
/// </summary>
public class StorageEncryptionService(IServiceScopeFactory scopes, OrgDirectory orgs, ILogger<StorageEncryptionService> log) : BackgroundService
{
    private const int Batch = 20;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Let startup (migrations, unit setup) finish first.
        try { await Task.Delay(TimeSpan.FromSeconds(30), ct); } catch (OperationCanceledException) { return; }
        foreach (var org in orgs.All)
        {
            try { await EncryptUnitAsync(org, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Encrypting stored documents failed for {Unit}", org.Slug); }
        }
    }

    private async Task EncryptUnitAsync(OrgInfo org, CancellationToken ct)
    {
        var done = 0;
        var failed = new HashSet<string>();
        while (!ct.IsCancellationRequested)
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
            var storage = scope.ServiceProvider.GetRequiredService<IDocumentStorage>();
            if (!storage.EncryptionEnabled) return;
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Deleted documents too: their files may still be kept.
            var paths = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant)
                .Where(d => !d.IsEncrypted && d.StoragePath != "" && !failed.Contains(d.StoragePath))
                .Select(d => d.StoragePath).Distinct().Take(Batch).ToListAsync(ct);
            if (paths.Count == 0) break;
            foreach (var path in paths)
            {
                try
                {
                    var docs = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant)
                        .Where(d => d.StoragePath == path && !d.IsEncrypted).ToListAsync(ct);
                    string newPath;
                    await using (var plain = await storage.OpenAsync(path, false, ct))
                    {
                        var (p, enc) = await storage.StoreAsync(plain, docs[0].FileName, docs[0].ContentType, ct);
                        if (!enc) return;
                        newPath = p;
                    }
                    foreach (var d in docs) { d.StoragePath = newPath; d.IsEncrypted = true; }
                    await db.SaveChangesAsync(ct);
                    // Delete the plain copy, unless something else (an encrypted record can't) still points at it.
                    if (!await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(d => d.StoragePath == path, ct))
                        await storage.DeleteAsync(path, ct);
                    done++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failed.Add(path);
                    log.LogWarning(ex, "Couldn't encrypt stored document {Path} for {Unit}", path, org.Slug);
                }
            }
        }
        if (done > 0) log.LogInformation("Encrypted {Count} stored document file(s) for {Unit}", done, org.Slug);
    }
}

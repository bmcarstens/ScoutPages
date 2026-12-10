using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Interfaces;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Progress of changing the document encryption key (see KeyRotationService), for Admin > Environment. Kept in memory: a
/// restart starts the count again, and files already on the new key count as done straight away.
/// </summary>
public class KeyRotationStatus
{
    private readonly object gate = new();

    /// <summary>off (no new key set), waiting (starting soon), running, complete, or failed (complete, but some files couldn't be re-encrypted).</summary>
    public string State { get; private set; } = "off";
    public int Total { get; private set; }
    /// <summary>Files on the new key: already on it, or re-encrypted now.</summary>
    public int Done { get; private set; }
    public int Failed { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public DateTime? FinishedAt { get; private set; }
    public string? LastError { get; private set; }

    public void Waiting() { lock (gate) State = "waiting"; }
    public void Start(int total) { lock (gate) { State = "running"; Total = total; Done = 0; Failed = 0; StartedAt = DateTime.UtcNow; FinishedAt = null; LastError = null; } }
    public void AddTotal(int count) { lock (gate) Total += count; }
    public void Succeeded() { lock (gate) Done++; }
    public void Failure(string error) { lock (gate) { Failed++; LastError = error; } }
    public void Finish() { lock (gate) { State = Failed > 0 ? "failed" : "complete"; FinishedAt = DateTime.UtcNow; } }

    public object Snapshot()
    {
        lock (gate)
            return new
            {
                state = State, total = Total, done = Done, failed = Failed,
                percent = Total == 0 ? (State is "complete" or "failed" ? 100 : 0) : (int)Math.Floor(100.0 * (Done + Failed) / Total),
                startedAt = StartedAt, finishedAt = FinishedAt, lastError = LastError,
            };
    }
}

/// <summary>
/// Changing the document encryption key: with STORAGE_ENCRYPTION_NEW_KEY set (and different from the current key), every
/// encrypted file still on the current key is stored again with the new one, in the background after startup. Unit by
/// unit, one file at a time with a short pause (requests aren't starved): the new copy is written beside the old one, the
/// document records are pointed at it, then the old file is deleted. Safe to interrupt: a restart carries on, counting
/// files already on the new key as done. A file that fails is logged and counted, and the rest carry on.
/// </summary>
public class KeyRotationService(IServiceScopeFactory scopes, OrgDirectory orgs, KeyRotationStatus status, ILogger<KeyRotationService> log)
    : BackgroundService
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(25);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using (var scope = scopes.CreateScope())
            if (!scope.ServiceProvider.GetRequiredService<IDocumentStorage>().RotationPending) return; // "off"
        status.Waiting();
        // Let startup (migrations, unit setup, encrypting any plain files) get going first.
        try { await Task.Delay(TimeSpan.FromSeconds(15), ct); } catch (OperationCanceledException) { return; }

        status.Start(0);
        log.LogWarning("STORAGE_ENCRYPTION_NEW_KEY is set: re-encrypting stored documents with the new key.");
        // Count everything first, so the progress is out of the real total.
        var work = new List<(OrgInfo Org, List<string> Paths)>();
        foreach (var org in orgs.All)
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Deleted documents too: their files are still kept.
            var paths = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant)
                .Where(d => d.IsEncrypted && d.StoragePath != "").Select(d => d.StoragePath).Distinct().ToListAsync(ct);
            work.Add((org, paths));
            status.AddTotal(paths.Count);
        }
        foreach (var (org, paths) in work)
        {
            foreach (var path in paths)
            {
                if (ct.IsCancellationRequested) return;
                try { await RotateAsync(org, path, ct); status.Succeeded(); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    status.Failure($"{path}: {ex.GetType().Name}");
                    log.LogWarning(ex, "Couldn't re-encrypt stored document {Path} for {Unit}", path, org.Slug);
                }
                await DeleteRetiredAsync(TimeSpan.FromSeconds(60), ct);
                try { await Task.Delay(Pause, ct); } catch (OperationCanceledException) { return; }
            }
        }
        // The last replaced files: once nothing can still be reading them.
        while (retired.Count > 0 && !ct.IsCancellationRequested)
        {
            await DeleteRetiredAsync(TimeSpan.FromSeconds(60), ct);
            if (retired.Count > 0) try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { return; }
        }
        status.Finish();
        var s = status.Snapshot();
        log.LogWarning("Re-encrypting stored documents finished: {Status}. When there are no failures, move STORAGE_ENCRYPTION_NEW_KEY into STORAGE_ENCRYPTION_KEY, clear it and restart.",
            System.Text.Json.JsonSerializer.Serialize(s));
    }

    /// <summary>One file: nothing to do when it's already on the new key; else a re-encrypted copy replaces it.</summary>
    private async Task RotateAsync(OrgInfo org, string path, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
        var storage = scope.ServiceProvider.GetRequiredService<IDocumentStorage>();
        if (!await storage.NeedsReencryptionAsync(path, ct)) return;
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var newPath = await storage.ReencryptAsync(path, ct);
        try
        {
            var docs = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(d => d.StoragePath == path).ToListAsync(ct);
            foreach (var d in docs) d.StoragePath = newPath;
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // The records still point at the old file: drop the copy.
            try { await storage.DeleteAsync(newPath, CancellationToken.None); } catch { /* left over; harmless */ }
            throw;
        }
        // Not deleted yet: a download that read the record just before may still be opening the old file.
        retired.Enqueue((org, path, DateTime.UtcNow));
    }

    /// <summary>Replaced files, deleted a minute after their replacement (see RotateAsync).</summary>
    private readonly Queue<(OrgInfo Org, string Path, DateTime At)> retired = new();

    private async Task DeleteRetiredAsync(TimeSpan after, CancellationToken ct)
    {
        while (retired.TryPeek(out var r) && DateTime.UtcNow - r.At >= after)
        {
            retired.Dequeue();
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(r.Org);
            try { await scope.ServiceProvider.GetRequiredService<IDocumentStorage>().DeleteAsync(r.Path, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Couldn't delete the replaced file {Path}", r.Path); }
        }
    }
}

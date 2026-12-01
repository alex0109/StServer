using Application.Constants;
using Application.Interfaces;
using Domain.Utility.Material;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Application.Sync;

public class CopySourceReport
{
    public bool IsGone { get; set; }
    public bool IsNotReady { get; set; }
    public int Copies { get; set; }
    public int Synced { get; set; }
    public int Failed { get; set; }
    public int MarkedGone { get; set; }
    public int Updated { get; set; }
    public int Added { get; set; }
    public int Removed { get; set; }
    public int Detached { get; set; }
    public int ProgressReset { get; set; }
}

public interface ICopySyncService
{
    // Brings every locked copy of the source to its current version, in batches
    Task<CopySourceReport> SyncSourceAsync(SyncSourceType type, Guid sourceId, CancellationToken cancellationToken = default);

    // One copy, in its own transaction under its own lock; null when it was not there or no longer needs it
    Task<CopySyncResult?> SyncCopyAsync(Guid materialId, SyncContent content);

    // Every source locked copies follow, for updates a run missed
    Task CatchUpAsync(CancellationToken cancellationToken = default);
}

public class CopySyncService : ICopySyncService
{
    private readonly IEnumerable<ISyncSource> _sources;
    private readonly ICopySyncRepository _copies;
    private readonly ILimitLock _locks;
    private readonly IServiceScopeFactory _scopes;
    private readonly CopySyncOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<CopySyncService> _logger;

    public CopySyncService(
        IEnumerable<ISyncSource> sources,
        ICopySyncRepository copies,
        ILimitLock locks,
        IServiceScopeFactory scopes,
        CopySyncOptions options,
        TimeProvider time,
        ILogger<CopySyncService> logger)
    {
        _sources = sources;
        _copies = copies;
        _locks = locks;
        _scopes = scopes;
        _options = options;
        _time = time;
        _logger = logger;
    }

    public async Task<CopySourceReport> SyncSourceAsync(
        SyncSourceType type, Guid sourceId, CancellationToken cancellationToken = default)
    {
        var report = new CopySourceReport();
        var source = _sources.Single(x => x.Type == type);
        var load = await source.LoadAsync(sourceId);

        if (load.IsGone)
        {
            report.IsGone = true;
            report.MarkedGone = await _copies.MarkSourceGoneAsync(type, sourceId, _time.GetUtcNow().UtcDateTime);
            Log(type, sourceId, report);
            return report;
        }

        if (load.Content is not { } content)
        {
            report.IsNotReady = true;
            return report;
        }

        var failed = new List<Guid>();
        var batchSize = Math.Max(1, _options.BatchSize);

        while (!cancellationToken.IsCancellationRequested)
        {
            var batch = await _copies.GetLaggingCopyIdsAsync(type, sourceId, content.Version, failed, batchSize);
            if (batch.Count == 0) break;

            foreach (var materialId in batch)
            {
                report.Copies++;

                // A fresh scope per copy: its own database context, nothing tracked from the copies before it
                try
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var sync = scope.ServiceProvider.GetRequiredService<ICopySyncService>();
                    var result = await sync.SyncCopyAsync(materialId, content);
                    if (result is null) continue;

                    report.Synced++;
                    report.Updated += result.Updated;
                    report.Added += result.Added;
                    report.Removed += result.Removed;
                    report.Detached += result.Detached;
                    report.ProgressReset += result.ProgressReset;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // One copy that can't be updated waits for the next run; the others go on
                    failed.Add(materialId);
                    report.Failed++;
                    _logger.LogError(exception, "Copy {MaterialId} of {Type} {SourceId} was not updated to version {Version}",
                        materialId, type, sourceId, content.Version);
                }
            }
        }

        Log(type, sourceId, report, content.Version);
        return report;
    }

    public async Task<CopySyncResult?> SyncCopyAsync(Guid materialId, SyncContent content)
    {
        // Two runs, or a run and the catch-up, never update one copy at the same time; the second finds it done
        await using var lockScope = await _locks.AcquireAsync(LimitScope.CopySync, materialId);

        var copy = await _copies.GetCopyAsync(materialId);
        var material = copy?.Material;
        if (copy is null || material!.LockedAt is null || material.SyncSourceGoneAt is not null
            || material.SyncedVersion >= content.Version)
        {
            return null;
        }

        var result = CopySynchronizer.Apply(copy, content, _time.GetUtcNow().UtcDateTime);

        _copies.AddNew(result.NewRows);
        await _copies.SaveChangesAsync();
        await lockScope.CommitAsync();

        return result;
    }

    public async Task CatchUpAsync(CancellationToken cancellationToken = default)
    {
        foreach (var source in _sources)
        {
            foreach (var sourceId in await _copies.GetFollowedSourceIdsAsync(source.Type))
            {
                if (cancellationToken.IsCancellationRequested) return;

                // A fresh scope per source too, so a long catch-up doesn't keep everything it read
                await using var scope = _scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICopySyncService>()
                    .SyncSourceAsync(source.Type, sourceId, cancellationToken);
            }
        }
    }

    private void Log(SyncSourceType type, Guid sourceId, CopySourceReport report, int? version = null)
    {
        if (report.Copies == 0 && report.MarkedGone == 0) return;

        _logger.LogInformation(
            "Copies of {Type} {SourceId} to version {Version}: {Copies} looked at, {Synced} updated, {Failed} failed, " +
            "{MarkedGone} marked gone; rows {Updated} changed, {Added} added, {Removed} removed, {Detached} kept as own, " +
            "{ProgressReset} progress reset",
            type, sourceId, version, report.Copies, report.Synced, report.Failed, report.MarkedGone,
            report.Updated, report.Added, report.Removed, report.Detached, report.ProgressReset);
    }
}

using Application.Constants;
using Application.DTOs.Library;
using Application.Interfaces;
using Application.Library;
using Domain.Utility.Library;
using Domain.Utility.Material;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Application.Sync;

public interface ILibraryCopyLockService
{
    // Copies made before locking that still match their library item get its keys and follow it; the rest stay as
    // they are. A dry run only reports
    Task<LibraryCopyLockReportDto> LockExistingAsync(bool dryRun, CancellationToken cancellationToken = default);
}

public class LibraryCopyLockService : ILibraryCopyLockService
{
    private const int DetailsShown = 500;

    private readonly ILibraryRepository _library;
    private readonly ICopySyncRepository _copies;
    private readonly ILimitLock _locks;
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly ILogger<LibraryCopyLockService> _logger;

    public LibraryCopyLockService(
        ILibraryRepository library,
        ICopySyncRepository copies,
        ILimitLock locks,
        IServiceScopeFactory scopes,
        TimeProvider time,
        ILogger<LibraryCopyLockService> logger)
    {
        _library = library;
        _copies = copies;
        _locks = locks;
        _scopes = scopes;
        _time = time;
        _logger = logger;
    }

    public async Task<LibraryCopyLockReportDto> LockExistingAsync(bool dryRun, CancellationToken cancellationToken = default)
    {
        var report = new LibraryCopyLockReportDto { DryRun = dryRun };

        foreach (var itemId in await _library.GetPublishedItemIdsAsync())
        {
            if (cancellationToken.IsCancellationRequested) break;

            var item = await _library.GetItemAsync(itemId);
            if (item is null || item.Status != LibraryItemStatus.Published) continue;
            report.Items++;

            var snapshot = LibrarySnapshotJson.FromDocument(item.Snapshot);
            var copyIds = await _copies.GetUnlockedLibraryCopyIdsAsync(item.Id);
            if (!LibrarySnapshotKeys.IsKeyed(snapshot))
            {
                if (copyIds.Count > 0) report.ItemsWithoutKeys++;
                continue;
            }

            var content = LibrarySnapshotSource.ToContent(snapshot, item.Version);

            foreach (var materialId in copyIds)
            {
                report.Copies++;
                try
                {
                    // A fresh scope per copy: one transaction each, nothing tracked from the copies before it
                    await using var scope = _scopes.CreateAsyncScope();
                    var service = (LibraryCopyLockService)scope.ServiceProvider.GetRequiredService<ILibraryCopyLockService>();
                    var match = await service.LockCopyAsync(materialId, item.Id, content, dryRun);
                    if (match is null) continue;

                    switch (match.Status)
                    {
                        case CopyMatchStatus.Lockable:
                            report.Locked++;
                            break;
                        case CopyMatchStatus.Modified:
                            report.Modified++;
                            break;
                        default:
                            report.Ambiguous++;
                            break;
                    }

                    if (match.Status != CopyMatchStatus.Lockable && report.Details.Count < DetailsShown)
                    {
                        report.Details.Add(new LibraryCopyLockDetailDto
                        {
                            MaterialId = materialId,
                            ItemId = item.Id,
                            ItemTitle = item.Title,
                            Status = match.Status.ToString(),
                            Reasons = [..match.Reasons],
                        });
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    report.Failed++;
                    _logger.LogError(exception, "Library copy {MaterialId} of {ItemId} could not be checked", materialId, item.Id);
                }
            }
        }

        _logger.LogInformation(
            "Existing library copies ({Mode}): {Items} items, {WithoutKeys} without keys, {Copies} copies, {Locked} locked, " +
            "{Modified} changed, {Ambiguous} unclear, {Failed} failed",
            dryRun ? "dry run" : "run", report.Items, report.ItemsWithoutKeys, report.Copies, report.Locked,
            report.Modified, report.Ambiguous, report.Failed);

        return report;
    }

    // Null when the copy is gone or was locked or unlocked in the meantime
    internal async Task<CopyMatch?> LockCopyAsync(Guid materialId, Guid itemId, SyncContent content, bool dryRun)
    {
        // The same lock as updates, so a copy is never checked and updated at the same time
        await using var lockScope = await _locks.AcquireAsync(LimitScope.CopySync, materialId);

        var copy = (await _copies.GetCopyAsync(materialId))?.Material;
        if (copy is null || copy.LockedAt is not null || copy.UnlockedAt is not null) return null;

        var match = ExistingCopyMatcher.Match(copy, content);
        if (dryRun || match.Status != CopyMatchStatus.Lockable) return match;

        ExistingCopyMatcher.Lock(copy, match, SyncSourceType.Library, itemId, content.Version, _time.GetUtcNow().UtcDateTime);
        await _copies.SaveChangesAsync();
        await lockScope.CommitAsync();

        return match;
    }
}

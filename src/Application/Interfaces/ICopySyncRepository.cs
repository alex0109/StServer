using Application.Sync;
using Domain.Utility.Material;

namespace Application.Interfaces;

public interface ICopySyncRepository
{
    // Tracked, with everything an update may touch
    Task<CopyForSync?> GetCopyAsync(Guid materialId);

    // Locked copies of the source behind the given version. Updated ones drop out by themselves; the ones that
    // failed in this run are skipped, so a run ends
    Task<List<Guid>> GetLaggingCopyIdsAsync(
        SyncSourceType type, Guid sourceId, int version, IReadOnlyCollection<Guid> skip, int take);

    // Sources that locked copies still follow
    Task<List<Guid>> GetFollowedSourceIdsAsync(SyncSourceType type);

    // The source is gone: its locked copies keep their content and stop waiting for updates
    Task<int> MarkSourceGoneAsync(SyncSourceType type, Guid sourceId, DateTime now);

    // Library copies made before locking: never locked, never made the learner's own
    Task<List<Guid>> GetUnlockedLibraryCopyIdsAsync(Guid libraryItemId);

    // Rows an update made, marked as new before saving
    void AddNew(IEnumerable<object> rows);

    Task SaveChangesAsync();
}

// Background updates of copies, started when a source changes
public interface ICopySyncJobs
{
    void SyncSource(SyncSourceType type, Guid sourceId);
}

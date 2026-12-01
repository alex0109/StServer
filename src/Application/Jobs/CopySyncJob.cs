using Application.Sync;
using Domain.Utility.Material;

namespace Application.Jobs;

// Updates of locked copies: right after their source changes, and a daily catch-up for anything a run missed
public class CopySyncJob
{
    private readonly ICopySyncService _sync;

    public CopySyncJob(ICopySyncService sync)
    {
        _sync = sync;
    }

    public Task SyncSource(SyncSourceType type, Guid sourceId) => _sync.SyncSourceAsync(type, sourceId);

    public Task CatchUp() => _sync.CatchUpAsync();
}

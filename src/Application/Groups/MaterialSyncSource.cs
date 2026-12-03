using Application.Interfaces;
using Application.Sync;
using Domain.Utility.Material;

namespace Application.Groups;

// Copies of group members follow the owner's material through its published snapshot
public class MaterialSyncSource : ISyncSource
{
    private readonly MaterialSourcePublisher _publisher;

    public MaterialSyncSource(MaterialSourcePublisher publisher)
    {
        _publisher = publisher;
    }

    public SyncSourceType Type => SyncSourceType.Material;

    public async Task<SyncLoad> LoadAsync(Guid sourceId)
    {
        var published = await _publisher.PublishAsync(sourceId);
        return published is null
            ? SyncLoad.Gone
            : new SyncLoad(LibrarySnapshotSource.ToContent(published.Snapshot, published.Version), false);
    }
}

using Application.Sync;
using Domain.Utility.Material;

namespace Application.Interfaces;

// Where locked copies take their content from. The synchronizer only knows this, never the kind of source
public interface ISyncSource
{
    SyncSourceType Type { get; }

    Task<SyncLoad> LoadAsync(Guid sourceId);
}

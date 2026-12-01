using Application.Interfaces;
using Application.Sync;
using Domain.Utility.Material;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class CopySyncRepository : ICopySyncRepository
{
    private readonly AppDbContext _db;

    public CopySyncRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<CopyForSync?> GetCopyAsync(Guid materialId)
    {
        var material = await _db.Materials
            .Include(x => x.Notes)
            .Include(x => x.Dictionaries).ThenInclude(x => x.Entries).ThenInclude(x => x.Progress)
            .Include(x => x.Questions).ThenInclude(x => x.Options)
            .Include(x => x.Questions).ThenInclude(x => x.Progress)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == materialId);
        if (material is null) return null;

        var podcast = await _db.MaterialPodcasts.FirstOrDefaultAsync(x => x.MaterialId == materialId);
        var video = await _db.MaterialVideos.FirstOrDefaultAsync(x => x.MaterialId == materialId);

        return new CopyForSync(material, podcast, video);
    }

    public Task<List<Guid>> GetLaggingCopyIdsAsync(
        SyncSourceType type, Guid sourceId, int version, IReadOnlyCollection<Guid> skip, int take) =>
        _db.Materials
            .Where(m => m.SyncSourceType == type && m.SyncSourceId == sourceId && m.LockedAt != null
                        && m.SyncSourceGoneAt == null && (m.SyncedVersion == null || m.SyncedVersion < version)
                        && !skip.Contains(m.Id))
            .OrderBy(m => m.Id)
            .Select(m => m.Id)
            .Take(take)
            .ToListAsync();

    public Task<List<Guid>> GetFollowedSourceIdsAsync(SyncSourceType type) =>
        _db.Materials
            .Where(m => m.SyncSourceType == type && m.SyncSourceId != null && m.LockedAt != null && m.SyncSourceGoneAt == null)
            .Select(m => m.SyncSourceId!.Value)
            .Distinct()
            .ToListAsync();

    public Task<int> MarkSourceGoneAsync(SyncSourceType type, Guid sourceId, DateTime now) =>
        _db.Materials
            .Where(m => m.SyncSourceType == type && m.SyncSourceId == sourceId && m.LockedAt != null && m.SyncSourceGoneAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.SyncSourceGoneAt, now));

    public Task<List<Guid>> GetUnlockedLibraryCopyIdsAsync(Guid libraryItemId) =>
        _db.Materials
            .Where(m => m.ImportedFromLibraryItemId == libraryItemId && m.LockedAt == null && m.UnlockedAt == null)
            .OrderBy(m => m.CreatedAt)
            .Select(m => m.Id)
            .ToListAsync();

    public void AddNew(IEnumerable<object> rows)
    {
        foreach (var row in rows) _db.Add(row);
    }

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}

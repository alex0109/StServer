using Application.Interfaces;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class MilestoneRepository : IMilestoneRepository
{
    private readonly AppDbContext _db;

    public MilestoneRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<List<MaterialMilestone>> GetAsync(Guid userId, Guid materialId) =>
        _db.MaterialMilestones.AsNoTracking()
            .Where(x => x.UserId == userId && x.MaterialId == materialId)
            .OrderBy(x => x.AchievedAt)
            .ToListAsync();

    // Straight to the database, outside the change tracker: a lost race is a skipped row, not a failed save
    public async Task<bool> TryAddAsync(MaterialMilestone m)
    {
        var inserted = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "MaterialMilestones"
                ("Id", "UserId", "MaterialId", "Type", "Threshold", "AchievedAt", "IsBackfilled", "CreatedAt")
            SELECT {m.Id}, {m.UserId}, {m.MaterialId}, {(int)m.Type}, {m.Threshold}, {m.AchievedAt}, {m.IsBackfilled}, {m.CreatedAt}
            WHERE EXISTS (SELECT 1 FROM "Materials" x WHERE x."Id" = {m.MaterialId})
            ON CONFLICT ("UserId", "MaterialId", "Type", "Threshold") DO NOTHING
            """);

        return inserted == 1;
    }

    public async Task<DateTime?> GetLiveSinceAsync(Guid userId) =>
        await _db.MaterialActivityEvents.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsBackfilled)
            .OrderBy(x => x.OccurredAt)
            .Select(x => (DateTime?)x.OccurredAt)
            .FirstOrDefaultAsync();
}

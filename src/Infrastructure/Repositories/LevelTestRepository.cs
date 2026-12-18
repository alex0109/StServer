using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Library;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class LevelTestRepository : ILevelTestRepository
{
    private readonly AppDbContext _db;

    public LevelTestRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task AddAsync(LevelTestAttempt attempt) => await _db.LevelTestAttempts.AddAsync(attempt);

    public Task<LevelTestAttempt?> GetAsync(Guid attemptId) =>
        _db.LevelTestAttempts.FirstOrDefaultAsync(x => x.Id == attemptId);

    public Task<LanguageLevel?> GetLevelAsync(Guid userId, string language) =>
        _db.LanguageLevels.FirstOrDefaultAsync(x => x.UserId == userId && x.Language == language);

    public Task<List<LanguageLevel>> GetLevelsAsync(Guid userId) =>
        _db.LanguageLevels.AsNoTracking().Where(x => x.UserId == userId).ToListAsync();

    public async Task AddLevelAsync(LanguageLevel level) => await _db.LanguageLevels.AddAsync(level);

    public void RemoveLevel(LanguageLevel level) => _db.LanguageLevels.Remove(level);

    public Task<List<LibraryItem>> GetLibraryItemsAsync(string language, int take) =>
        _db.LibraryItems.AsNoTracking()
            .Where(x => x.Status == LibraryItemStatus.Published && x.Language == language)
            .OrderByDescending(x => x.ImportsCount)
            .ThenBy(x => x.Id)
            .Take(take)
            .ToListAsync();

    public Task<int> DeleteStaleAsync(DateTime guestCutoff, DateTime unfinishedCutoff) =>
        _db.LevelTestAttempts
            .Where(x => (x.UserId == null && x.CreatedAt < guestCutoff)
                        || (x.FinishedAt == null && x.CreatedAt < unfinishedCutoff))
            .ExecuteDeleteAsync();

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}

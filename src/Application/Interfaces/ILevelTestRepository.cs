using Domain.Entities;

namespace Application.Interfaces;

public interface ILevelTestRepository
{
    Task AddAsync(LevelTestAttempt attempt);
    Task<LevelTestAttempt?> GetAsync(Guid attemptId);
    Task<LanguageLevel?> GetLevelAsync(Guid userId, string language);
    Task<List<LanguageLevel>> GetLevelsAsync(Guid userId);
    Task AddLevelAsync(LanguageLevel level);
    void RemoveLevel(LanguageLevel level);
    // Published library materials in this language, the most added first
    Task<List<LibraryItem>> GetLibraryItemsAsync(string language, int take);
    // Guests' attempts nobody claimed and unfinished attempts, older than the cutoffs
    Task<int> DeleteStaleAsync(DateTime guestCutoff, DateTime unfinishedCutoff);
    Task SaveChangesAsync();
}

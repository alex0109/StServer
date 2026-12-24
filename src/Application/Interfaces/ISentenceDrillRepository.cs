using Domain.Entities;

namespace Application.Interfaces;

public interface ISentenceDrillRepository
{
    Task<SentenceDrillAttempt?> GetAsync(Guid attemptId, Guid userId);

    // False when an attempt with this id is already there (a second request at the same moment)
    Task<bool> TryAddAsync(SentenceDrillAttempt attempt);

    Task SaveChangesAsync();

    // Words the learner studies in the language, for the word task: due ones first, then studied, then newest.
    // Empty when the user has no dictionary in the language
    Task<List<DictionaryEntry>> GetWordCandidatesAsync(Guid userId, string languageCode, DateTime now, int take);

    // Corrections of the learner's finished drills, so a rule broken in drills counts with the same rule in essays.
    // Newest drills first, enough of them to cover the recurring window
    Task<List<Application.Essays.ReviewedCorrectionRow>> GetReviewedCorrectionsAsync(Guid userId, string? language);
}

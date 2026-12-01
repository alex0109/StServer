using Application.DTOs.Essay;
using Domain.Entities;
using Domain.Utility.Essay;

namespace Application.Interfaces;

// An essay note as the move to essays reads it
public sealed record EssayNoteRow(
    Guid Id,
    Guid UserId,
    Guid MaterialId,
    string Title,
    System.Text.Json.JsonDocument? TextContent,
    string? EssayTask,
    string? EssayFormat,
    System.Text.Json.JsonDocument? EssayReview,
    DateTime CreatedAt,
    DateTime UpdatedAt);

// A correction with what its learning actions need of the essay
public sealed record OwnedCorrection(
    Guid CorrectionId,
    Guid EssayId,
    Guid? MaterialId,
    string? Language,
    EssayCorrectionCategory Category,
    string Original,
    string Suggestion,
    string Explanation);

public sealed record ExistingWord(
    Guid EntryId, string Term, string Translation, Guid DictionaryId, string DictionaryTitle, Guid MaterialId, string MaterialTitle);

// What was already made from a correction
public sealed record CorrectionLinks(Guid? DictionaryEntryId, Guid? QuestionId);

public interface IEssayRepository
{
    Task<List<EssayListItemDto>> ListAsync(Guid userId, string? language, EssayStatus? status, EssayTaskType? taskType, Guid? materialId);

    // With drafts and the material; null when it is not the user's
    Task<Essay?> GetAsync(Guid essayId, Guid userId);

    // The newest review of the newest submitted draft, with its corrections
    Task<EssayReview?> GetLatestReviewAsync(Guid essayId);

    Task AddAsync(Essay essay);

    void Remove(Essay essay);

    void AddDraft(EssayDraft draft);

    // Saves the text only if the draft still has this version and is not submitted; false otherwise
    Task<bool> TrySaveDraftAsync(Guid draftId, int expectedVersion, string text, int wordCount, DateTime now);

    Task<EssayDraft?> GetDraftAsync(Guid draftId);

    Task TouchAsync(Guid essayId, DateTime now);

    Task<string?> GetMaterialTitleAsync(Guid materialId, Guid userId);

    Task<string?> GetStudyLanguageAsync(Guid userId);

    // The move from essay notes, in id order
    Task<List<EssayNoteRow>> GetEssayNotesAsync(Guid? afterId, int take);

    // Essays already made from these notes, with drafts and reviews
    Task<Dictionary<Guid, Essay>> GetByLegacyNotesAsync(IReadOnlyCollection<Guid> noteIds);

    Task<Dictionary<Guid, string?>> GetStudyLanguagesAsync(IReadOnlyCollection<Guid> userIds);

    // Deletes these essay notes; questions made from them stay in the material without the link
    Task<int> DeleteEssayNotesAsync(IReadOnlyCollection<Guid> noteIds);

    // Removes a migrated essay's review and corrections before they are copied again
    void RemoveReviews(IEnumerable<EssayReview> reviews);

    // Which notes have an essay made from them
    Task<Dictionary<Guid, Guid>> GetEssayIdsForNotesAsync(IReadOnlyCollection<Guid> noteIds);

    // Reviews: a live one is pending or completed; a draft has at most one
    Task<EssayReview?> GetLiveReviewAsync(Guid draftId);

    // A completed review of an earlier draft of the same essay with exactly this text
    Task<EssayReview?> FindCompletedReviewByHashAsync(Guid essayId, string textHash, Guid exceptDraftId);

    // Locks the draft for a review if it still has this version and is not submitted; false otherwise
    Task<bool> TrySubmitDraftAsync(Guid draftId, int expectedVersion, string textHash, DateTime now);

    // The draft can be edited again (its review failed or the text was not an essay)
    Task UnsubmitDraftAsync(Guid draftId);

    // False when the draft already has a live review (unique index): another request got there first
    Task<bool> TryAddReviewAsync(EssayReview review);

    Task SetReviewUsageAsync(Guid reviewId, Guid usageId);

    Task DeleteReviewAsync(Guid reviewId);

    Task SetStatusAsync(Guid essayId, EssayStatus status, DateTime now);

    // For the owner's poll: null when the review is not of this essay
    Task<EssayReview?> GetReviewAsync(Guid reviewId, Guid essayId);

    // For the background job, tracked, with the draft and the essay
    Task<EssayReview?> GetReviewForJobAsync(Guid reviewId);

    Task<List<EssayReview>> GetPendingBeforeAsync(DateTime before);

    // Reservations of reviews still running for this essay, released when the essay is deleted
    Task<List<Guid>> GetPendingUsageIdsAsync(Guid essayId);

    // Overall scores of the completed reviews of the essay's drafts, by draft
    Task<Dictionary<Guid, int>> GetDraftScoresAsync(Guid essayId);

    // The completed review of one draft, with its corrections
    Task<EssayReview?> GetCompletedReviewAsync(Guid draftId);

    // Words of the material for the challenge: due ones first, then the most missed, then never studied
    Task<List<Application.DTOs.Essay.ChallengeWordDto>> GetChallengeWordsAsync(Guid materialId, Guid userId, DateTime now, int take);

    Task<int> CountChallengeWordsAsync(Guid materialId, Guid userId);

    // Read aloud: marks the review as being recorded unless it already is or was; false when another request won
    Task<bool> TryStartAudioAsync(Guid reviewId);

    Task ResetAudioAsync(Guid reviewId);

    Task SetAudioUsageAsync(Guid reviewId, Guid usageId);

    // For the recording job, tracked, with draft, essay and corrections
    Task<EssayReview?> GetReviewForAudioAsync(Guid reviewId);

    void AddSpeechUsage(SpeechUsage usage);

    // What a deleted essay leaves behind: its recordings and their running reservations
    Task<List<(string? Path, Guid? UsageId, EssayAudioStatus? Status)>> GetAudioAsync(Guid essayId);

    // The essay of a progress card: its language, exam, drafts and completed reviews, oldest first
    Task<Application.ShareCards.EssayCardInput?> GetEssayCardAsync(Guid essayId, Guid userId);

    // Statistics
    Task<List<(Guid EssayId, string? Language, bool Reviewed)>> GetEssayCountsAsync(Guid userId);

    Task<List<(Guid ReviewId, Guid EssayId, string Language, string? Format, DateTime ReviewedAt, int Score, string? ExamResult, System.Text.Json.JsonDocument? Criteria)>>
        GetCompletedReviewsAsync(Guid userId, string? language, string? format);

    Task<List<(string RuleCode, EssayCorrectionCategory Category, DateTime ReviewedAt)>> GetRuleHitsAsync(Guid userId, string? language, DateTime since);

    // Learning from corrections
    Task<OwnedCorrection?> GetCorrectionAsync(Guid correctionId, Guid userId);

    // A word of the user with this term (any case) in any of their dictionaries
    Task<ExistingWord?> FindWordAsync(Guid userId, string term);

    Task<List<(Guid Id, string Title)>> GetDictionariesAsync(Guid materialId, Guid userId);

    Task<Guid?> GetAutoMaterialAsync(Guid userId, string language);

    // Marks the material as the language's "From my essays"; false when the user already has one (made in parallel)
    Task<bool> TryMarkAutoMaterialAsync(Guid materialId, Guid userId, string language);

    Task<string> GetInterfaceLanguageAsync(Guid userId);

    Task SetEntrySourceAsync(Guid entryId, Guid correctionId);

    Task SetQuestionSourceAsync(Guid questionId, Guid correctionId);

    Task<(Guid QuestionId, Guid MaterialId, string MaterialTitle)?> FindCardAsync(Guid correctionId);

    Task<Dictionary<Guid, CorrectionLinks>> GetCorrectionLinksAsync(IReadOnlyCollection<Guid> correctionIds, Guid userId);

    // Corrections of the latest completed review of each of the user's essays, newest essays first
    Task<List<Application.Essays.ReviewedCorrectionRow>> GetReviewedCorrectionsAsync(Guid userId, string? language);

    Task SaveChangesAsync();

    void ClearTracked();
}

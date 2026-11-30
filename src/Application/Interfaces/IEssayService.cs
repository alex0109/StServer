using Application.DTOs.Essay;
using Domain.Utility.Essay;

namespace Application.Interfaces;

// What a save of a draft came to: saved, or refused because another tab saved first
public sealed record EssayDraftSaveResult(EssayDraftSavedDto? Saved, EssayDraftConflictDto? Conflict);

public interface IEssayService
{
    bool IsOn { get; }

    Task<List<EssayListItemDto>> ListAsync(string? language, EssayStatus? status, EssayTaskType? taskType, Guid? materialId);

    // Null when the essay is not the user's
    Task<EssayDto?> GetAsync(Guid essayId);

    // Null when the material or topic is not the user's or does not exist
    Task<EssayDto?> CreateAsync(EssayCreateDto dto);

    Task<EssayDto?> UpdateAsync(Guid essayId, EssayUpdateDto dto);

    Task<bool> DeleteAsync(Guid essayId);

    Task<EssayDraftSaveResult?> SaveDraftAsync(Guid essayId, Guid draftId, EssayDraftSaveDto dto);

    // A new draft that starts from the text of the latest one, which must be submitted
    Task<EssayDto?> CreateDraftAsync(Guid essayId);

    // Exam mode: the server starts the timer of the draft (once); the time comes from the topic or the exam
    Task<EssayDto?> StartExamAsync(Guid essayId, Guid draftId);

    // The challenge: three words of the essay's material to use in this draft (once)
    Task<EssayDto?> TakeChallengeAsync(Guid essayId, Guid draftId);

    // One draft with its completed review, for comparing drafts
    Task<EssayDraftWithReviewDto?> GetDraftAsync(Guid essayId, Guid draftId);
}

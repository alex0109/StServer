using Application.DTOs.Essay;

namespace Application.Interfaces;

// Sending a draft for the red-pen review, and reading how it is going
public interface IEssaySubmissionService
{
    // Null when the essay or draft is not the user's. IsNew: a review was started now (and paid for); otherwise
    // the existing review of this draft, or of an earlier draft with the same text, comes back free
    Task<(EssayReviewDto Review, bool IsNew)?> SubmitAsync(Guid essayId, Guid draftId);

    Task<EssayReviewDto?> GetReviewAsync(Guid essayId, Guid reviewId);
}

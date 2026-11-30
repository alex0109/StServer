using Application.Ai;
using Application.Ai.Prompts;
using Domain.Utility.Essay;

namespace Application.Interfaces;

// What a review is asked about: the submitted text, its task and exam, the essay's language, the feedback language
public sealed record EssayReviewInput(string Text, string? Task, string? Format, string Language, string FeedbackLanguage,
    IReadOnlyList<string>? ChallengeWords = null);

public enum EssayReviewOutcomeKind
{
    Completed,
    // A valid answer that says the text is not an essay in its language: no review instead of a garbage one
    Rejected,
    // No provider answered, or the answer was not usable
    Failed,
}

public sealed record EssayReviewOutcome(
    EssayReviewOutcomeKind Kind,
    EssayReviewDraft? Draft = null,
    EssayRejectReason? RejectReason = null,
    bool IsTextTruncated = false,
    AiCompletion? Completion = null,
    string? PromptVersion = null,
    string? RubricVersion = null);

// Writes the review of one draft with units reserved in the user's request. The AI is one implementation; tests
// replace it, so no test ever calls a real model
public interface IEssayReviewer
{
    Task<EssayReviewOutcome> ReviewAsync(EssayReviewInput input, AiReservation reservation, CancellationToken cancellationToken = default);
}

// Background work of the essays section
public interface IEssayJobs
{
    void Review(Guid reviewId);
}

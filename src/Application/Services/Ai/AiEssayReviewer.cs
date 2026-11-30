using Application.Ai;
using Application.Ai.Prompts;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Profile;
using Domain.Utility.Essay;
using Microsoft.Extensions.Logging;

namespace Application.Services.Ai;

// The red-pen review by AI: the exam's rubric or the general one, marks with context and rule codes, a check that
// the text is an essay in its language. The essay goes into the prompt only as data between random tags
public class AiEssayReviewer : IEssayReviewer
{
    private readonly IAiService _ai;
    private readonly ILogger<AiEssayReviewer>? _logger;

    public AiEssayReviewer(IAiService ai, ILogger<AiEssayReviewer>? logger = null)
    {
        _ai = ai;
        _logger = logger;
    }

    public async Task<EssayReviewOutcome> ReviewAsync(EssayReviewInput input, AiReservation reservation, CancellationToken cancellationToken = default)
    {
        var format = EssayFormat.FromCode(input.Format);
        var redPen = new EssayRedPenOptions(input.Language, EssayLanguages.Name(input.Language) ?? input.Language, input.ChallengeWords);
        var feedback = ProfileLanguages.PromptName(input.FeedbackLanguage);

        IAiPrompt<EssayReviewDraft> prompt;
        bool truncated;
        string rubric;
        if (format is null)
        {
            var general = new EssayReviewPrompt(input.Text, input.Task, feedback, redPen);
            (prompt, truncated, rubric) = (general, general.IsTextTruncated, EssayReviewPrompt.RubricVersion);
        }
        else
        {
            var exam = new ExamEssayReviewPrompt(input.Text, input.Task, format, feedback, redPen);
            (prompt, truncated, rubric) = (exam, exam.IsTextTruncated, ExamEssayReviewPrompt.RubricVersion(format));
        }

        // A text that is not an essay in its language is "unusable": forgiven a few times a day like any empty answer
        EssayReviewDraft? answered = null;
        bool Usable(EssayReviewDraft draft)
        {
            answered = draft;
            return draft.RedPen is { InExpectedLanguage: true, IsEssay: true };
        }

        try
        {
            var result = await _ai.RunReservedAsync(prompt, reservation, new AiUnits<EssayReviewDraft>(1), Usable,
                "The text could not be reviewed", cancellationToken);
            return new EssayReviewOutcome(EssayReviewOutcomeKind.Completed, result.Value, null, truncated, result.Completion,
                EssayRedPen.PromptVersion, rubric);
        }
        catch (AiOutputException) when (answered?.RedPen is { } check)
        {
            var reason = !check.IsEssay ? EssayRejectReason.NotAnEssay : EssayRejectReason.WrongLanguage;
            return new EssayReviewOutcome(EssayReviewOutcomeKind.Rejected, null, reason, truncated, null, EssayRedPen.PromptVersion, rubric);
        }
        catch (Exception exception) when (exception is AiOutputException or AiUnavailableException or AiProviderException)
        {
            // Only the kind of failure is logged, never the text
            _logger?.LogWarning("Essay review failed: {Error}", exception.GetType().Name);
            return new EssayReviewOutcome(EssayReviewOutcomeKind.Failed, null, null, truncated, null, EssayRedPen.PromptVersion, rubric);
        }
    }
}

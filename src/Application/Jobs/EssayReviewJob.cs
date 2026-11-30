using Application.Ai;
using Application.Essays;
using Application.Interfaces;
using Application.MaterialHistory;
using Domain.Entities;
using Domain.Utility.Ai;
using Domain.Utility.Essay;
using Microsoft.Extensions.Logging;
using ReviewEntity = Domain.Entities.EssayReview;
using CorrectionEntity = Domain.Entities.EssayCorrection;

namespace Application.Jobs;

// Writes the red-pen review of a submitted draft in the background. The essay may be deleted while it runs: then
// nothing is written. Marks are found in the draft by the server (never by offsets from the model); marks that
// can't be found or overlap are dropped and counted. Only ids and counts are logged, never text
public class EssayReviewJob
{
    // No review takes this long; one still pending was lost with its process
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

    private readonly IEssayRepository _essays;
    private readonly IEssayReviewer _reviewer;
    private readonly TimeProvider _time;
    private readonly ILogger<EssayReviewJob> _logger;
    private readonly IMaterialActivityRecorder? _activity;

    public EssayReviewJob(
        IEssayRepository essays,
        IEssayReviewer reviewer,
        TimeProvider time,
        ILogger<EssayReviewJob> logger,
        IMaterialActivityRecorder? activity = null)
    {
        _essays = essays;
        _reviewer = reviewer;
        _time = time;
        _logger = logger;
        _activity = activity;
    }

    public async Task Run(Guid reviewId)
    {
        var review = await _essays.GetReviewForJobAsync(reviewId);
        if (review is null || review.Status != EssayReviewStatus.Pending) return;

        var draft = review.Draft;
        var essay = draft.Essay;

        EssayReviewOutcome outcome;
        if (review.AiUsageId is not { } usageId || essay.Language is null)
        {
            outcome = new EssayReviewOutcome(EssayReviewOutcomeKind.Failed);
        }
        else
        {
            var challenge = EssayJson.ReadList<Application.DTOs.Essay.ChallengeWordDto>(draft.ChallengeWords).Select(x => x.Term).ToList();
            var input = new EssayReviewInput(draft.Text, essay.Task, review.Format, essay.Language, review.FeedbackLanguage ?? "en-GB", challenge);
            outcome = await _reviewer.ReviewAsync(input, new AiReservation(usageId, AiUsageSource.Quota, 1, 0));
        }

        var now = _time.GetUtcNow().UtcDateTime;
        review.CompletedAt = now;
        review.IsTextTruncated = outcome.IsTextTruncated;
        review.PromptVersion = outcome.PromptVersion ?? review.PromptVersion;
        review.RubricVersion = outcome.RubricVersion ?? review.RubricVersion;
        if (outcome.Completion is { } completion)
        {
            review.Provider = completion.Provider;
            review.Model = completion.Model;
            review.InputTokens = (int)Math.Min(completion.InputTokens, int.MaxValue);
            review.OutputTokens = (int)Math.Min(completion.OutputTokens, int.MaxValue);
        }

        if (outcome is { Kind: EssayReviewOutcomeKind.Completed, Draft: { } result })
        {
            var (anchored, dropped) = Complete(review, draft, result);
            essay.Status = EssayStatus.Reviewed;
            essay.UpdatedAt = now;

            if (essay.MaterialId is { } materialId && review.OverallScore is { } score)
                _activity?.Record(MaterialActivities.EssayReviewed(essay, materialId, review.Id, now, score, draft.WordCount,
                    review.Corrections.Count, review.Format));

            _logger.LogInformation("Essay review {ReviewId} done: {Anchored} marks, {Dropped} dropped", review.Id, anchored, dropped);
        }
        else
        {
            review.Status = outcome.Kind == EssayReviewOutcomeKind.Rejected ? EssayReviewStatus.Rejected : EssayReviewStatus.Failed;
            review.RejectReason = outcome.RejectReason;
            // The draft can be edited and sent again
            draft.SubmittedAt = null;
            draft.TextHash = null;
            essay.Status = EssayStatus.Draft;
            essay.UpdatedAt = now;
            _logger.LogInformation("Essay review {ReviewId} ended as {Status}", review.Id, review.Status);
        }

        try
        {
            await _essays.SaveChangesAsync();
        }
        catch (Exception exception) when (exception.GetType().Name == "DbUpdateConcurrencyException")
        {
            // Deleted while the review ran: nothing to write
            _logger.LogInformation("Essay review {ReviewId} finished after its essay was deleted", review.Id);
        }
    }

    // Reviews a lost process left pending: failed, and their drafts can be sent again. Their reserved units come
    // back through AiUsageService.ReleaseStaleAsync
    public async Task<int> Sweep()
    {
        var stale = await _essays.GetPendingBeforeAsync(_time.GetUtcNow().UtcDateTime - StaleAfter);
        foreach (var review in stale)
        {
            review.Status = EssayReviewStatus.Failed;
            review.CompletedAt = _time.GetUtcNow().UtcDateTime;
            review.Draft.SubmittedAt = null;
            review.Draft.TextHash = null;
            review.Draft.Essay.Status = EssayStatus.Draft;
        }

        if (stale.Count > 0)
        {
            await _essays.SaveChangesAsync();
            _logger.LogWarning("Marked {Count} essay reviews that never finished as failed", stale.Count);
        }

        return stale.Count;
    }

    private static (int Anchored, int Dropped) Complete(ReviewEntity review, EssayDraft draft, Ai.Prompts.EssayReviewDraft result)
    {
        var marks = result.RedPen?.Marks ?? [];
        var anchors = CorrectionAnchoring.Locate(draft.Text,
            marks.Select(x => new AnchorRequest(x.Original, x.ContextBefore, x.ContextAfter)).ToList());
        var kept = CorrectionAnchoring.KeepNonOverlapping(anchors.Select((a, i) => (a, marks[i].Severity)).ToList());

        var position = 0;
        foreach (var index in kept.OrderBy(i => anchors[i]!.Value.Start))
        {
            var mark = marks[index];
            var anchor = anchors[index]!.Value;
            // Found, but spread over far more text than the mark: not trusted
            if (anchor.Length > CorrectionEntity.MaxFragmentLength) continue;
            review.Corrections.Add(new CorrectionEntity
            {
                Id = Guid.NewGuid(),
                ReviewId = review.Id,
                Position = position++,
                StartOffset = anchor.Start,
                EndOffset = anchor.End,
                // What is really in the text, not the model's copy of it
                OriginalText = draft.Text[anchor.Start..anchor.End],
                SuggestedText = mark.Correction,
                Explanation = mark.Explanation,
                Category = mark.Category,
                RuleCode = mark.RuleCode,
                Severity = mark.Severity,
            });
        }

        review.Status = EssayReviewStatus.Completed;
        review.Criteria = EssayJson.ToDocument(result.Criteria);
        review.OverallScore = EssayRules.Overall(result.Criteria);
        review.ExamResult = result.ExamResult;
        review.Strengths = EssayJson.ToDocument(result.Strengths);
        review.Improvements = EssayJson.ToDocument(result.Improvements);
        review.TaxonomyVersion = RuleTaxonomy.Version;
        review.UsedChallengeWords = EssayJson.ToDocument(result.RedPen?.UsedWords ?? []);

        return (kept.Count, marks.Count - kept.Count);
    }
}

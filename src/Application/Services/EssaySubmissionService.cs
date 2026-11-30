using Application.Ai.Prompts;
using Application.DTOs.Essay;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Mappers;
using Domain.Utility.Ai;
using Domain.Utility.Essay;
using ReviewEntity = Domain.Entities.EssayReview;

namespace Application.Services;

// Sends a draft for review. The draft is locked first (only if it is still the version the user saw), then the
// review row is added (one live review per draft), then one unit is reserved and the job is queued. A double click
// or an unchanged text gets the review that exists and pays nothing; a refused reservation undoes everything
public class EssaySubmissionService : IEssaySubmissionService
{
    private readonly IEssayRepository _essays;
    private readonly IAiService _ai;
    private readonly IEssayJobs _jobs;
    private readonly IUserContext _user;
    private readonly IUserProfileService? _profiles;
    private readonly EssaysOptions _options;
    private readonly TimeProvider _time;

    public EssaySubmissionService(
        IEssayRepository essays,
        IAiService ai,
        IEssayJobs jobs,
        IUserContext user,
        EssaysOptions options,
        TimeProvider time,
        IUserProfileService? profiles = null)
    {
        _essays = essays;
        _ai = ai;
        _jobs = jobs;
        _user = user;
        _options = options;
        _time = time;
        _profiles = profiles;
    }

    public async Task<(EssayReviewDto Review, bool IsNew)?> SubmitAsync(Guid essayId, Guid draftId)
    {
        var userId = _user.UserId;
        var essay = await _essays.GetAsync(essayId, userId);
        var draft = essay?.Drafts.FirstOrDefault(x => x.Id == draftId);
        if (essay is null || draft is null) return null;

        if (await _essays.GetLiveReviewAsync(draft.Id) is { } live) return (EssayMapper.ToDto(live), false);

        if (essay.Language is null)
            throw new BadRequestException("Choose the language of the essay before sending it for a review");

        var now = _time.GetUtcNow().UtcDateTime;
        var lockedNow = draft.SubmittedAt is null;
        if (lockedNow)
        {
            // Checked before anything is reserved, so a short text costs nothing
            if (EssayRules.CountWords(draft.Text) < EssayRules.MinWords)
                throw new BadRequestException($"The essay is too short to review, write at least {EssayRules.MinWords} words");
            if (draft.Text.Length > _options.MaxChars)
                throw new BadRequestException($"The essay is too long: at most {_options.MaxChars} characters");

            var hash = EssayText.Hash(draft.Text);

            // The same text was already reviewed in an earlier draft: that review, free
            if (await _essays.FindCompletedReviewByHashAsync(essay.Id, hash, draft.Id) is { } same)
                return (EssayMapper.ToDto(same), false);

            if (!await _essays.TrySubmitDraftAsync(draft.Id, draft.Version, hash, now))
            {
                // Another request locked it first (its review comes back), or another tab saved newer text
                _essays.ClearTracked();
                if (await _essays.GetLiveReviewAsync(draft.Id) is { } winner) return (EssayMapper.ToDto(winner), false);
                throw new ConflictException("The text changed in the meantime; it was saved, send it again");
            }
        }

        var feedback = _profiles is null ? "en-GB" : await _profiles.GetEssayFeedbackLanguageAsync(userId);
        var format = EssayFormat.FromCode(essay.Format);
        var review = new ReviewEntity
        {
            Id = Guid.NewGuid(),
            DraftId = draft.Id,
            UserId = userId,
            Status = EssayReviewStatus.Pending,
            Format = format?.Code,
            FeedbackLanguage = feedback,
            PromptVersion = EssayRedPen.PromptVersion,
            RubricVersion = format is null ? EssayReviewPrompt.RubricVersion : ExamEssayReviewPrompt.RubricVersion(format),
            TaxonomyVersion = RuleTaxonomy.Version,
            // Exam mode: still written after the time (and its grace) was up
            WrittenOvertime = draft.ExamEndsAt is { } ends && draft.UpdatedAt > ends.AddSeconds(_options.ExamGraceSeconds),
            CreatedAt = now,
        };

        if (!await _essays.TryAddReviewAsync(review))
        {
            _essays.ClearTracked();
            if (await _essays.GetLiveReviewAsync(draft.Id) is { } winner) return (EssayMapper.ToDto(winner), false);
            throw new ConflictException("The essay is being sent for a review already");
        }

        try
        {
            var reservation = await _ai.ReserveAsync(AiFeature.EssayReview);
            await _essays.SetReviewUsageAsync(review.Id, reservation.Id);
            review.AiUsageId = reservation.Id;
        }
        catch
        {
            // No quota, no credits or no account: as if nothing was sent
            await _essays.DeleteReviewAsync(review.Id);
            if (lockedNow) await _essays.UnsubmitDraftAsync(draft.Id);
            throw;
        }

        await _essays.SetStatusAsync(essay.Id, EssayStatus.InReview, now);
        _jobs.Review(review.Id);

        return (EssayMapper.ToDto(review), true);
    }

    public async Task<EssayReviewDto?> GetReviewAsync(Guid essayId, Guid reviewId)
    {
        if (await _essays.GetAsync(essayId, _user.UserId) is null) return null;

        var review = await _essays.GetReviewAsync(reviewId, essayId);
        if (review is null) return null;
        var links = await _essays.GetCorrectionLinksAsync(review.Corrections.Select(x => x.Id).ToList(), _user.UserId);
        return EssayMapper.ToDto(review, links);
    }
}

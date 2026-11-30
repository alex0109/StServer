using Application.DTOs.Essay;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Domain.Utility.Ai;
using Domain.Utility.Essay;

namespace Application.Services;

// Reading the corrected text aloud: one recording per review, paid once (one unit per started 2000 characters,
// from the read-aloud quota or credits), kept in the user's private storage and played through short-lived links
public class EssayAudioService : IEssayAudioService
{
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(1);

    private readonly IEssayRepository _essays;
    private readonly IAiService _ai;
    private readonly IEssayAudioJobs _jobs;
    private readonly ISpeechSynthesizer _speech;
    private readonly IAudioStorage _storage;
    private readonly IUserContext _user;

    public EssayAudioService(
        IEssayRepository essays,
        IAiService ai,
        IEssayAudioJobs jobs,
        ISpeechSynthesizer speech,
        IAudioStorage storage,
        IUserContext user)
    {
        _essays = essays;
        _ai = ai;
        _jobs = jobs;
        _speech = speech;
        _storage = storage;
        _user = user;
    }

    public async Task<EssayAudioDto?> StartAsync(Guid essayId, Guid reviewId)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        if (essay is null) return null;
        var review = await _essays.GetReviewAsync(reviewId, essayId);
        if (review is null) return null;

        if (review.Status != EssayReviewStatus.Completed)
            throw new BadRequestException("Only a reviewed essay can be read aloud");
        if (review.AudioStatus is EssayAudioStatus.Ready or EssayAudioStatus.Generating) return ToDto(review.AudioStatus.Value, review.AudioPath);
        if (!_speech.IsConfigured || !_storage.IsConfigured)
            throw new AiUnavailableException("Reading aloud is not available right now");

        var draft = await _essays.GetDraftAsync(review.DraftId)
                    ?? throw new ConflictException("The draft is gone");
        var text = EssayAudio.CorrectedText(draft.Text, review.Corrections
            .Where(x => x.StartOffset is not null && x.EndOffset is not null)
            .Select(x => new AppliedCorrection(x.StartOffset!.Value, x.EndOffset!.Value, x.SuggestedText)));

        // A double click starts one recording
        if (!await _essays.TryStartAudioAsync(review.Id)) return await GetAsync(essayId, reviewId);

        try
        {
            var reservation = await _ai.ReserveAsync(AiFeature.EssayReadAloud, EssayAudio.Units(text));
            await _essays.SetAudioUsageAsync(review.Id, reservation.Id);
        }
        catch
        {
            await _essays.ResetAudioAsync(review.Id);
            throw;
        }

        _jobs.Record(review.Id);
        return new EssayAudioDto { Status = EssayAudioStatus.Generating };
    }

    public async Task<EssayAudioDto?> GetAsync(Guid essayId, Guid reviewId)
    {
        if (await _essays.GetAsync(essayId, _user.UserId) is null) return null;
        var review = await _essays.GetReviewAsync(reviewId, essayId);
        if (review?.AudioStatus is not { } status) return null;
        return ToDto(status, review.AudioPath);
    }

    private EssayAudioDto ToDto(EssayAudioStatus status, string? path) => new()
    {
        Status = status,
        Url = status == EssayAudioStatus.Ready && path is not null && _storage.IsConfigured
            ? _storage.GetReadUrl(path, LinkLifetime).ToString()
            : null,
    };
}

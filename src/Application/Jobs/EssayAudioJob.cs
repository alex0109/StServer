using Application.Ai;
using Application.Essays;
using Application.Interfaces;
using Application.Podcasts;
using Domain.Entities;
using Domain.Utility.Essay;
using Microsoft.Extensions.Logging;

namespace Application.Jobs;

// Records the corrected text of a review: sentence by sentence in pieces the speech service takes, one voice of
// the essay's language, joined into one MP3 in private storage. The reserved units are committed when it is
// stored and released when it fails. Only ids and lengths are logged, never text
public class EssayAudioJob
{
    private readonly IEssayRepository _essays;
    private readonly ISpeechSynthesizer _speech;
    private readonly IAudioStorage _storage;
    private readonly IAiUsageService _usage;
    private readonly TimeProvider _time;
    private readonly ILogger<EssayAudioJob> _logger;

    public EssayAudioJob(
        IEssayRepository essays,
        ISpeechSynthesizer speech,
        IAudioStorage storage,
        IAiUsageService usage,
        TimeProvider time,
        ILogger<EssayAudioJob> logger)
    {
        _essays = essays;
        _speech = speech;
        _storage = storage;
        _usage = usage;
        _time = time;
        _logger = logger;
    }

    public async Task Run(Guid reviewId)
    {
        var review = await _essays.GetReviewForAudioAsync(reviewId);
        if (review is null || review.AudioStatus != EssayAudioStatus.Generating) return;

        var essay = review.Draft.Essay;
        var text = EssayAudio.CorrectedText(review.Draft.Text, review.Corrections
            .Where(x => x.StartOffset is not null && x.EndOffset is not null)
            .Select(x => new AppliedCorrection(x.StartOffset!.Value, x.EndOffset!.Value, x.SuggestedText)));

        var usage = new SpeechUsage
        {
            Id = Guid.NewGuid(),
            UserId = essay.UserId,
            EssayReviewId = review.Id,
            Language = essay.Language ?? "",
            CreatedAt = _time.GetUtcNow().UtcDateTime,
        };
        _essays.AddSpeechUsage(usage);

        string? path = null;
        try
        {
            var parts = new List<byte[]>();
            foreach (var batch in EssayAudio.Batches(text))
            {
                parts.Add(await _speech.SynthesizeAsync(essay.Language ?? "", [new PodcastLine(PodcastSpeaker.Host, batch)]));
                usage.Characters += batch.Length;
            }

            path = EssayAudio.Path(essay.UserId, review.Id);
            await _storage.UploadAsync(path, Mp3Audio.Join(parts), "audio/mpeg");

            review.AudioPath = path;
            review.AudioStatus = EssayAudioStatus.Ready;
            usage.Succeeded = true;
            if (review.AudioUsageId is { } usageId)
                await _usage.CommitAsync(usageId, new AiCompletion
                {
                    Text = "",
                    Provider = "AzureSpeech",
                    Model = "speech",
                    InputTokens = usage.Characters,
                });
            _logger.LogInformation("Essay review {ReviewId} read aloud: {Characters} characters", review.Id, usage.Characters);
        }
        catch (Exception exception)
        {
            review.AudioStatus = EssayAudioStatus.Failed;
            if (review.AudioUsageId is { } usageId) await _usage.ReleaseAsync(usageId);
            _logger.LogWarning("Reading essay review {ReviewId} aloud failed: {Error}", review.Id, exception.GetType().Name);
        }

        try
        {
            await _essays.SaveChangesAsync();
        }
        catch (Exception exception) when (exception.GetType().Name == "DbUpdateConcurrencyException")
        {
            // The essay was deleted while it was recorded: the file goes too
            if (path is not null) await _storage.DeleteAsync(path);
        }
    }
}

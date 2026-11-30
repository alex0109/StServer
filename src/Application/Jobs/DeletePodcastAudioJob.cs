using Application.Interfaces;
using Application.Podcasts;

namespace Application.Jobs;

// After an account is deleted: every recorded podcast and essay reading of it leaves the file storage too
public class DeletePodcastAudioJob
{
    private readonly IAudioStorage _storage;

    public DeletePodcastAudioJob(IAudioStorage storage)
    {
        _storage = storage;
    }

    public async Task Run(Guid userId)
    {
        if (!_storage.IsConfigured) return;
        await _storage.DeletePrefixAsync(PodcastRules.UserPrefix(userId));
        // Read-aloud recordings of essays go the same way
        await _storage.DeletePrefixAsync(Application.Essays.EssayAudio.UserPrefix(userId));
    }
}

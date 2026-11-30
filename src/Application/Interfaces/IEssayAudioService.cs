using Application.DTOs.Essay;

namespace Application.Interfaces;

// The corrected text of a review read aloud
public interface IEssayAudioService
{
    // Starts the recording (one paid reading per review) or returns the one there is; null when not the user's
    Task<EssayAudioDto?> StartAsync(Guid essayId, Guid reviewId);

    Task<EssayAudioDto?> GetAsync(Guid essayId, Guid reviewId);
}

public interface IEssayAudioJobs
{
    void Record(Guid reviewId);
}

using Application.DTOs.WordExercise;

namespace Application.Interfaces;

public interface IWordExerciseService
{
    // Null when the session or the word is not the user's
    Task<WordCheckResponseDto?> CheckAsync(Guid sessionId, WordCheckRequestDto dto, CancellationToken cancellationToken = default);

    // A correction as an open question in the word's material; asking twice gives the same card
    Task<WordCheckCardDto?> MakeCardAsync(Guid attemptId, int index);
}

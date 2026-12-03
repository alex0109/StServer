using Domain.Entities;

namespace Application.Interfaces;

public interface IWordExerciseRepository
{
    Task<WordExerciseAttempt?> GetAsync(Guid attemptId, Guid userId);
    // False when an attempt with this id is already there (a second request at the same moment)
    Task<bool> TryAddAsync(WordExerciseAttempt attempt);
    Task SaveChangesAsync();
}

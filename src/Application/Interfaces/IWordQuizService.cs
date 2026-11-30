using Application.DTOs.Dictionary;

namespace Application.Interfaces;

public interface IWordQuizService
{
    // Null when the user has no such word
    // reverse: the card showed the translation first, so the word itself is picked
    Task<WordQuizDto?> GetQuizAsync(Guid entryId, bool reverse = false);
}

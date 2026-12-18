using Application.DTOs.LevelTest;

namespace Application.Interfaces;

// Reads a user's levels for other features, the AI companion among them; works outside a request too
public interface ILanguageLevels
{
    // Null when the user has no level for this language
    Task<LanguageLevelDto?> GetAsync(Guid userId, string language);
    Task<IReadOnlyList<LanguageLevelDto>> ListAsync(Guid userId);
}

using Domain.Entities;

namespace Application.Interfaces;

public interface IEssayPromptRepository
{
    Task<List<EssayPrompt>> ListActiveAsync(string language, string? level);

    Task<List<EssayPrompt>> ListAllAsync(string? language);

    Task<EssayPrompt?> GetAsync(Guid id);

    Task<HashSet<string>> GetSeedKeysAsync();

    Task AddAsync(EssayPrompt prompt);

    void Remove(EssayPrompt prompt);

    Task SaveChangesAsync();
}

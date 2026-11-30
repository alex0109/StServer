using Application.DTOs.Essay;

namespace Application.Interfaces;

public interface IEssayPromptService
{
    Task<List<EssayPromptDto>> ListAsync(string language, string? level);

    Task<List<EssayPromptAdminDto>> ListForAdminAsync(string? language);

    Task<EssayPromptAdminDto> CreateAsync(EssayPromptSaveDto dto);

    Task<EssayPromptAdminDto?> UpdateAsync(Guid id, EssayPromptSaveDto dto);

    // A topic shipped with the app is switched off instead, or the next start would bring it back
    Task<bool> DeleteAsync(Guid id);
}

public interface IEssayTopicService
{
    Task<EssayTopicDto> GenerateAsync(EssayTopicGenerateDto dto, CancellationToken cancellationToken = default);
}

public interface IEssayPromptSeeder
{
    // Adds the topics shipped with the app that are not in the database yet; returns how many
    Task<int> SeedAsync();
}

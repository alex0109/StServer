using Application.DTOs.Ai;

namespace Application.Interfaces;

public interface IMaterialGenerationService
{
    Task<MaterialGenerateResultDto> GenerateAsync(MaterialGenerateDto dto, CancellationToken cancellationToken = default);
}

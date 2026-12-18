using Application.DTOs.LevelTest;

namespace Application.Interfaces;

// The language level test. A guest proves an attempt is theirs with the token from the start; a signed-in user owns
// theirs by account
public interface ILevelTestService
{
    IReadOnlyList<LevelTestLanguageDto> GetLanguages();
    Task<LevelTestStateDto> StartAsync(LevelTestStartDto dto);
    Task<LevelTestStateDto> GetAsync(Guid attemptId, string? token);
    Task<LevelTestStateDto> AnswerAsync(Guid attemptId, string? token, LevelTestAnswerDto dto);
    // A guest's finished attempt becomes the signed-in user's, and its level goes to their profile
    Task<LevelTestStateDto> ClaimAsync(Guid attemptId, string? token);
    Task<LevelWritingResultDto> SubmitWritingAsync(Guid attemptId, LevelWritingSubmitDto dto, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LanguageLevelDto>> GetMyLevelsAsync();
    Task<bool> DeleteMyLevelAsync(string language);
}

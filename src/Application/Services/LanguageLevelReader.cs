using Application.DTOs.LevelTest;
using Application.Interfaces;
using Application.LevelTest;
using Domain.Entities;

namespace Application.Services;

// A user's language levels for other features; only the repository, so it works in jobs as well as in requests
public class LanguageLevelReader : ILanguageLevels
{
    private readonly ILevelTestRepository _repo;

    public LanguageLevelReader(ILevelTestRepository repo)
    {
        _repo = repo;
    }

    public async Task<LanguageLevelDto?> GetAsync(Guid userId, string language) =>
        await _repo.GetLevelAsync(userId, language) is { } row ? LanguageLevelText.ToDto(row) : null;

    public async Task<IReadOnlyList<LanguageLevelDto>> ListAsync(Guid userId) => ToDtos(await _repo.GetLevelsAsync(userId));

    // The latest measured first
    public static IReadOnlyList<LanguageLevelDto> ToDtos(IEnumerable<LanguageLevel> rows) =>
        rows.OrderByDescending(x => x.MeasuredAt).Select(LanguageLevelText.ToDto).ToList();
}

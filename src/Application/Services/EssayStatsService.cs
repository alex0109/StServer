using Application.DTOs.Essay;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;

namespace Application.Services;

public interface IEssayStatsService
{
    Task<EssayStatsDto> GetAsync(string? language, string? format);
}

// Progress of the user's essays, read from their reviews: no table of its own
public class EssayStatsService : IEssayStatsService
{
    public const int TopMistakes = 5;

    private readonly IEssayRepository _essays;
    private readonly IUserContext _user;
    private readonly TimeProvider _time;

    public EssayStatsService(IEssayRepository essays, IUserContext user, TimeProvider time)
    {
        _essays = essays;
        _user = user;
        _time = time;
    }

    public async Task<EssayStatsDto> GetAsync(string? language, string? format)
    {
        if (language is not null && !EssayLanguages.IsKnown(language)) throw new BadRequestException("Unknown essay language");
        if (format is not null && !EssayFormat.TryParse(format, out _)) throw new BadRequestException("Unknown essay format");

        var userId = _user.UserId;
        var now = _time.GetUtcNow().UtcDateTime;
        var counts = (await _essays.GetEssayCountsAsync(userId))
            .Where(x => language is null || x.Language == language)
            .ToList();
        var reviews = await _essays.GetCompletedReviewsAsync(userId, language, format);
        var hits = await _essays.GetRuleHitsAsync(userId, language, now.AddDays(-90));

        return new EssayStatsDto
        {
            Essays = counts.Count,
            ReviewedEssays = counts.Count(x => x.Reviewed),
            Languages = counts.Where(x => x.Language is not null)
                .GroupBy(x => x.Language!)
                .Select(g => new EssayLanguageCountDto(g.Key, g.Count()))
                .OrderByDescending(x => x.Essays)
                .ToList(),
            Points = reviews.Select(x => new EssayScorePointDto
            {
                ReviewId = x.ReviewId,
                EssayId = x.EssayId,
                Language = x.Language,
                Format = x.Format,
                ReviewedAt = x.ReviewedAt,
                Score = x.Score,
                ExamResult = x.ExamResult,
                Criteria = EssayJson.ReadList<EssayCriterionScore>(x.Criteria).ToDictionary(c => c.Criterion.ToString(), c => c.Score),
            }).ToList(),
            TopMistakes = hits
                .GroupBy(x => x.RuleCode)
                .Select(g => new EssayMistakeTrendDto
                {
                    RuleCode = g.Key,
                    Category = g.GroupBy(x => x.Category).OrderByDescending(c => c.Count()).First().Key,
                    Total = g.Count(),
                    Last30Days = g.Count(x => x.ReviewedAt >= now.AddDays(-30)),
                    Previous30Days = g.Count(x => x.ReviewedAt < now.AddDays(-30) && x.ReviewedAt >= now.AddDays(-60)),
                })
                .OrderByDescending(x => x.Total)
                .ThenBy(x => x.RuleCode)
                .Take(TopMistakes)
                .ToList(),
        };
    }
}

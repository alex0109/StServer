using Application.Statistics;
using Domain.Utility.Activity;

namespace Application.MaterialHistory.Milestones;

// A local day with study on the material: when it started and ended, and the mastery it ended with
public sealed record ActiveDay(DateOnly Date, DateTime FirstAt, DateTime LastAt, double MasteryPercent);

// Everything the rules read about one material, built once per evaluation
public sealed class MilestoneContext
{
    public required Guid MaterialId { get; init; }
    public required TimeZoneInfo TimeZone { get; init; }
    public required DateTime UtcNow { get; init; }
    // The material's events, oldest first
    public required IReadOnlyList<ActivityPoint> Events { get; init; }
    // Days with study on it, oldest first
    public required IReadOnlyList<ActiveDay> Days { get; init; }
    // When each word was learned, oldest first
    public required IReadOnlyList<DateTime> WordsLearnedAt { get; init; }

    // Finishing or reopening a material is not studying it
    public static bool IsStudy(MaterialActivityType type) =>
        type is not (MaterialActivityType.MaterialCompleted or MaterialActivityType.MaterialReopened);

    public static MilestoneContext Build(
        Guid materialId,
        TimeZoneInfo timeZone,
        DateTime utcNow,
        IEnumerable<ActivityPoint> events,
        IReadOnlyList<MasteryItem> items,
        IReadOnlyList<ItemReview> reviews)
    {
        var ordered = events.Where(x => x.MaterialId == materialId).OrderBy(x => x.At).ToList();
        var timelines = items.Select(item => (Item: item, Timeline: MaterialMastery.Timeline(item, reviews))).ToList();

        var days = ordered
            .Where(x => IsStudy(x.Type))
            .GroupBy(x => UserTimeZone.LocalDate(x.At, timeZone))
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var end = UserTimeZone.EndOfLocalDayUtc(g.Key, timeZone);
                return new ActiveDay(g.Key, g.First().At, g.Last().At,
                    MaterialMastery.PercentAt(timelines, end < utcNow ? end : utcNow));
            })
            .ToList();

        return new MilestoneContext
        {
            MaterialId = materialId,
            TimeZone = timeZone,
            UtcNow = utcNow,
            Events = ordered,
            Days = days,
            WordsLearnedAt = timelines
                .Where(x => x.Item.IsWord)
                .Select(x => MaterialMastery.LearnedAt(x.Timeline))
                .OfType<DateTime>()
                .Order()
                .ToList(),
        };
    }
}

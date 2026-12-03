using Application.MaterialHistory;
using Application.Statistics;
using Domain.Utility.Activity;
using Domain.Utility.Group;

namespace Application.Groups;

// A member's day as the group sees it. Points can't be farmed: the day itself is worth DayPoints, and each
// question or card answered right on its first try that day adds one, at most MaxAnswerPoints a day
public sealed record ScoredDay(DateOnly Date, bool Active, int FirstAttempts, int FirstCorrect, int Points);

// Who belonged to a group and when, for the days it counts
public sealed record MemberSpan(Guid MemberId, DateTime JoinedAt, DateTime? LeftAt);

public sealed record DayOutcome(DateOnly Date, StreakMode Mode, int Expected, int Active)
{
    // A day nobody was expected on neither keeps nor breaks the streak
    public bool Kept => Expected > 0 && Active >= Expected;
}

public static class GroupScoring
{
    public const int DayPoints = 10;
    public const int MaxAnswerPoints = 20;

    // The group's days of one member's events, in the group's time zone
    public static Dictionary<DateOnly, ScoredDay> Days(IEnumerable<ActivityPoint> events, TimeZoneInfo timeZone) =>
        events
            .Where(x => StudyActivity.CountsAsStudy(x.Type))
            .GroupBy(x => UserTimeZone.LocalDate(x.At, timeZone))
            .ToDictionary(x => x.Key, day =>
            {
                // The first try at each question or card of the day is the one that counts
                var first = day
                    .Where(x => StudyActivity.IsAnswer(x.Type) && x.ItemId is not null)
                    .OrderBy(x => x.At)
                    .GroupBy(x => x.ItemId)
                    .Select(x => x.First())
                    .ToList();
                // A taken-back answer helps the learner, it earns nothing in the group
                var correct = first.Count(x => x.Correct == true && !x.Overridden);

                return new ScoredDay(day.Key, true, first.Count, correct, DayPoints + Math.Min(MaxAnswerPoints, correct));
            });

    // Monday of the week the day is in
    public static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    // A member counts on a day they were in for the whole of it: joined before it began, still in when it ended
    public static bool CountsOn(MemberSpan member, DateOnly day, TimeZoneInfo timeZone) =>
        member.JoinedAt < UserTimeZone.StartOfLocalDayUtc(day, timeZone)
        && (member.LeftAt is null || member.LeftAt >= UserTimeZone.EndOfLocalDayUtc(day, timeZone));

    public static DayOutcome Outcome(
        DateOnly day, StreakMode mode, IEnumerable<MemberSpan> members, Func<Guid, bool> studied, TimeZoneInfo timeZone)
    {
        var expected = members.Where(x => CountsOn(x, day, timeZone)).ToList();
        return new DayOutcome(day, mode, expected.Count, expected.Count(x => studied(x.MemberId)));
    }

    // Collective days in a row up to yesterday, and today once everyone has studied. A day in the other mode,
    // a missed day or a day nobody looked at ends it; a day nobody was expected on is passed over
    public static int CollectiveStreak(IReadOnlyDictionary<DateOnly, DayOutcome> closed, DayOutcome today, DateOnly since)
    {
        var streak = 0;
        for (var day = today.Date.AddDays(-1); day >= since; day = day.AddDays(-1))
        {
            if (!closed.TryGetValue(day, out var outcome) || outcome.Mode != StreakMode.Collective) break;
            if (outcome.Expected == 0) continue;
            if (!outcome.Kept) break;
            streak++;
        }

        return today.Mode == StreakMode.Collective && today.Kept ? streak + 1 : streak;
    }

    // Places by points, then days of study, then name: the same order everywhere a ranking is shown
    public static List<Guid> Ranking(IEnumerable<(Guid MemberId, int Points, int Days, string Name)> members) =>
        members
            .OrderByDescending(x => x.Points)
            .ThenByDescending(x => x.Days)
            .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => x.MemberId)
            .ToList();

    // The mode a day had: a chosen change starts on its day
    public static StreakMode ModeOn(DateOnly day, StreakMode mode, StreakMode? next, DateOnly? from) =>
        next is { } nextMode && from is { } start && day >= start ? nextMode : mode;
}

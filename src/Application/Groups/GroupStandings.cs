using Application.Interfaces;
using Application.MaterialHistory;
using Application.Statistics;
using Domain.Entities;
using Domain.Utility.Activity;
using Domain.Utility.Group;

namespace Application.Groups;

public sealed record MemberStanding(
    Guid MemberId,
    // In the member's own time zone, like their streak everywhere else
    bool StudiedToday,
    int Streak,
    // This week of the group (from Monday, the group's time zone)
    int WeekDays,
    int WeekPoints,
    int WeekFirstAttempts,
    int WeekFirstCorrect,
    double? Progress,
    // The group's own day: whether the member counts for the group's streak today, and whether they studied
    bool ExpectedToday = false,
    bool StudiedGroupToday = false);

public sealed record GroupStanding(
    DateOnly Today,
    DateOnly WeekStart,
    StreakMode Mode,
    IReadOnlyDictionary<Guid, MemberStanding> Members,
    // Collective mode only: the group's streak and who of those expected today already studied
    int? CollectiveStreak,
    int ExpectedToday,
    int ActiveToday);

// What a group shows about its members: streaks, this week's points and progress, live from their study.
// The group's own finished days are written once by CloseDaysAsync, so the collective streak never moves back
public class GroupStandings
{
    // How far back a streak is looked for
    private const int StreakDays = 400;
    // Days a late run still closes; older ones stay open and simply don't count
    private const int CatchUpDays = 14;

    private readonly IStudyGroupRepository _groups;
    private readonly TimeProvider _time;

    public GroupStandings(IStudyGroupRepository groups, TimeProvider time)
    {
        _groups = groups;
        _time = time;
    }

    public async Task<GroupStanding> ComputeAsync(StudyGroup group, IReadOnlyList<GroupMemberView> members)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var timeZone = UserTimeZone.Resolve(group.TimeZone);
        var today = UserTimeZone.LocalDate(now, timeZone);
        var weekStart = GroupScoring.WeekStart(today);
        var mode = GroupScoring.ModeOn(today, group.StreakMode, group.NextStreakMode, group.NextStreakModeFrom);

        var withMaterial = members.Where(x => x.MaterialId is not null).ToList();
        var materialIds = withMaterial.Select(x => x.MaterialId!.Value).Distinct().ToList();
        var userIds = withMaterial.Select(x => x.UserId).Distinct().ToList();

        // From the week's start, or yesterday on a Monday: yesterday may still wait to be closed
        var from = weekStart < today.AddDays(-1) ? weekStart : today.AddDays(-1);
        var events = await _groups.GetStudyEventsAsync(materialIds, UserTimeZone.StartOfLocalDayUtc(from, timeZone));
        var byMaterial = events.ToLookup(x => x.MaterialId);
        var scored = materialIds.ToDictionary(x => x, x => GroupScoring.Days(byMaterial[x], timeZone));

        bool StudiedOn(Guid memberId, DateOnly day) =>
            members.FirstOrDefault(x => x.MemberId == memberId)?.MaterialId is { } materialId
            && scored.TryGetValue(materialId, out var days) && days.ContainsKey(day);

        var spans = members.Select(x => new MemberSpan(x.MemberId, x.JoinedAt, x.LeftAt ?? x.RemovedAt)).ToList();
        var todayOutcome = GroupScoring.Outcome(today, mode, spans, id => StudiedOn(id, today), timeZone);

        int? collective = null;
        if (mode == StreakMode.Collective)
        {
            var closed = (await _groups.GetGroupDaysAsync(group.Id, today.AddDays(-StreakDays)))
                .ToDictionary(x => x.LocalDate, x => new DayOutcome(x.LocalDate, x.Mode, x.Expected, x.Active));
            var since = UserTimeZone.LocalDate(group.CreatedAt, timeZone);

            // Yesterday is closed within the hour; until then it is read live
            var yesterday = today.AddDays(-1);
            if (yesterday >= since && !closed.ContainsKey(yesterday))
            {
                closed[yesterday] = GroupScoring.Outcome(yesterday,
                    GroupScoring.ModeOn(yesterday, group.StreakMode, group.NextStreakMode, group.NextStreakModeFrom),
                    spans, id => StudiedOn(id, yesterday), timeZone);
            }

            collective = GroupScoring.CollectiveStreak(closed, todayOutcome, since);
        }

        var timeZones = await _groups.GetTimeZonesAsync(userIds);
        var studyDays = (await _groups.GetStudyDaysAsync(userIds, materialIds, today.AddDays(-StreakDays))).ToLookup(x => x.MaterialId, x => x.Date);
        var mastery = await _groups.GetLatestMasteryAsync(userIds, materialIds);

        var standings = new Dictionary<Guid, MemberStanding>();
        foreach (var member in members.Where(x => x.IsActive))
        {
            if (member.MaterialId is not { } materialId)
            {
                standings[member.MemberId] = new MemberStanding(member.MemberId, false, 0, 0, 0, 0, 0, null,
                    spans.Any(x => x.MemberId == member.MemberId && GroupScoring.CountsOn(x, today, timeZone)));
                continue;
            }

            // The member's own days: the daily stats, and today's events as they happen
            var memberZone = UserTimeZone.Resolve(timeZones.GetValueOrDefault(member.UserId));
            var memberToday = UserTimeZone.LocalDate(now, memberZone);
            var days = studyDays[materialId].ToHashSet();
            foreach (var point in byMaterial[materialId].Where(x => StudyActivity.CountsAsStudy(x.Type)))
                days.Add(UserTimeZone.LocalDate(point.At, memberZone));
            var (streak, _) = StudyCalendar.Streak(days, memberToday);

            var week = scored[materialId].Values.Where(x => x.Date >= weekStart && x.Date <= today).ToList();
            standings[member.MemberId] = new MemberStanding(
                member.MemberId,
                days.Contains(memberToday),
                streak,
                week.Count,
                week.Sum(x => x.Points),
                week.Sum(x => x.FirstAttempts),
                week.Sum(x => x.FirstCorrect),
                mastery.TryGetValue(materialId, out var percent) ? Math.Round(percent, 1) : null,
                spans.Any(x => x.MemberId == member.MemberId && GroupScoring.CountsOn(x, today, timeZone)),
                scored[materialId].ContainsKey(today));
        }

        return new GroupStanding(today, weekStart, mode, standings, collective, todayOutcome.Expected, todayOutcome.Active);
    }

    // Each member's points and days of study between two days of the group, both included
    public async Task<Dictionary<Guid, (int Points, int Days)>> PointsAsync(
        StudyGroup group, IReadOnlyList<GroupMemberView> members, DateOnly from, DateOnly to)
    {
        var timeZone = UserTimeZone.Resolve(group.TimeZone);
        var materialIds = members.Where(x => x.MaterialId is not null).Select(x => x.MaterialId!.Value).Distinct().ToList();
        var events = await _groups.GetStudyEventsAsync(materialIds, UserTimeZone.StartOfLocalDayUtc(from, timeZone));
        var byMaterial = events.ToLookup(x => x.MaterialId);

        return members.ToDictionary(x => x.MemberId, member =>
        {
            if (member.MaterialId is not { } materialId) return (0, 0);
            var days = GroupScoring.Days(byMaterial[materialId], timeZone).Values.Where(x => x.Date >= from && x.Date <= to).ToList();
            return (days.Sum(x => x.Points), days.Count);
        });
    }

    // Writes the group's finished days that aren't written yet, then starts a mode chosen for today.
    // A day already there is never changed
    public async Task<int> CloseDaysAsync(StudyGroup group)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var timeZone = UserTimeZone.Resolve(group.TimeZone);
        var today = UserTimeZone.LocalDate(now, timeZone);
        var since = UserTimeZone.LocalDate(group.CreatedAt, timeZone);

        var last = await _groups.GetLastGroupDayAsync(group.Id);
        var first = new[] { since, last?.AddDays(1) ?? since, today.AddDays(-CatchUpDays) }.Max();
        var written = 0;

        if (first < today)
        {
            var materialIds = group.Members.Where(x => x.MaterialId is not null).Select(x => x.MaterialId!.Value).Distinct().ToList();
            var events = await _groups.GetStudyEventsAsync(materialIds, UserTimeZone.StartOfLocalDayUtc(first, timeZone));
            var byMaterial = events.ToLookup(x => x.MaterialId);
            var scored = materialIds.ToDictionary(x => x, x => GroupScoring.Days(byMaterial[x], timeZone));
            var spans = group.Members.Select(x => new MemberSpan(x.Id, x.JoinedAt, x.LeftAt ?? x.RemovedAt)).ToList();

            for (var day = first; day < today; day = day.AddDays(1))
            {
                var date = day;
                var outcome = GroupScoring.Outcome(
                    date,
                    GroupScoring.ModeOn(date, group.StreakMode, group.NextStreakMode, group.NextStreakModeFrom),
                    spans,
                    id => group.Members.First(x => x.Id == id).MaterialId is { } materialId
                          && scored[materialId].ContainsKey(date),
                    timeZone);

                if (await _groups.TryAddGroupDayAsync(new GroupDay
                    {
                        GroupId = group.Id,
                        LocalDate = date,
                        Mode = outcome.Mode,
                        Expected = outcome.Expected,
                        Active = outcome.Active,
                        Kept = outcome.Kept,
                        ComputedAt = now,
                    }))
                {
                    written++;
                }
            }
        }

        // Only after the days before it were written with the mode they had
        if (group is { NextStreakMode: { } next, NextStreakModeFrom: { } from } && from <= today)
        {
            group.StreakMode = next;
            group.NextStreakMode = null;
            group.NextStreakModeFrom = null;
            await _groups.SaveChangesAsync();
        }

        return written;
    }
}

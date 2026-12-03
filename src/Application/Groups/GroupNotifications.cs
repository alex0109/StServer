using System.Globalization;
using Application.DTOs.Notification;
using Application.Interfaces;
using Application.Statistics;
using Domain.Entities;
using Domain.Utility.Group;

namespace Application.Groups;

public class GroupNotifications : IGroupNotifications
{
    private const int StreakDays = 400;

    private readonly IStudyGroupRepository _groups;
    private readonly GroupStandings _standings;
    private readonly TimeProvider _time;

    public GroupNotifications(IStudyGroupRepository groups, GroupStandings standings, TimeProvider time)
    {
        _groups = groups;
        _standings = standings;
        _time = time;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task<GroupDigestData?> DigestAsync(Guid userId)
    {
        var items = new List<GroupDigestItem>();

        foreach (var group in await _groups.ListForUserAsync(userId))
        {
            var timeZone = UserTimeZone.Resolve(group.TimeZone);
            var today = UserTimeZone.LocalDate(Now, timeZone);
            var yesterday = today.AddDays(-1);
            var since = UserTimeZone.LocalDate(group.CreatedAt, timeZone);
            if (yesterday < since) continue;

            var views = await _groups.GetMemberViewsAsync(group.Id);
            var active = views.Where(x => x.IsActive).ToList();
            var me = active.FirstOrDefault(x => x.UserId == userId);
            if (me is null) continue;

            var joined = active
                .Where(x => x.UserId != userId && UserTimeZone.LocalDate(x.JoinedAt, timeZone) == yesterday && !string.IsNullOrWhiteSpace(x.Nickname))
                .Select(x => x.Nickname!)
                .ToList();

            // Yesterday was written by the hourly job soon after it ended
            int? streak = null;
            bool? kept = null;
            var closed = (await _groups.GetGroupDaysAsync(group.Id, today.AddDays(-StreakDays)))
                .ToDictionary(x => x.LocalDate, x => new DayOutcome(x.LocalDate, x.Mode, x.Expected, x.Active));
            if (closed.TryGetValue(yesterday, out var day) && day is { Mode: StreakMode.Collective, Expected: > 0 })
            {
                kept = day.Kept;
                // Today counts for nothing yet: the streak as yesterday left it
                streak = GroupScoring.CollectiveStreak(closed, new DayOutcome(today, StreakMode.Collective, 0, 0), since);
            }

            // Places this week after yesterday, and the day before it: a move is news, the same place isn't
            int? rank = null, change = null;
            if (active.Count >= 2)
            {
                var weekStart = GroupScoring.WeekStart(yesterday);
                rank = await RankAsync(group, active, me, weekStart, yesterday);
                if (yesterday > weekStart)
                {
                    var before = await RankAsync(group, active, me, weekStart, yesterday.AddDays(-1));
                    change = before - rank.Value;
                }
            }

            if (joined.Count == 0 && kept is null && change is null or 0) continue;
            items.Add(new GroupDigestItem(group.Id, group.Name, joined, streak, kept, rank, change == 0 ? null : change));
        }

        return items.Count > 0 ? new GroupDigestData(items) : null;
    }

    public async Task<WeeklyRankingData?> WeeklyAsync(Guid userId)
    {
        var items = new List<WeeklyRankingItem>();
        DateOnly? from = null, to = null;

        foreach (var group in await _groups.ListForUserAsync(userId))
        {
            var timeZone = UserTimeZone.Resolve(group.TimeZone);
            var weekStart = GroupScoring.WeekStart(UserTimeZone.LocalDate(Now, timeZone)).AddDays(-7);
            var weekEnd = weekStart.AddDays(6);

            var views = await _groups.GetMemberViewsAsync(group.Id);
            var active = views.Where(x => x.IsActive).ToList();
            var me = active.FirstOrDefault(x => x.UserId == userId);
            if (me is null || active.Count < 2) continue;

            var points = await _standings.PointsAsync(group, active, weekStart, weekEnd);
            if (points.Values.All(x => x.Points == 0)) continue;

            var order = GroupScoring.Ranking(active.Select(x => (x.MemberId, points[x.MemberId].Points, points[x.MemberId].Days, x.Nickname ?? "")));
            var leader = active.First(x => x.MemberId == order[0]);

            items.Add(new WeeklyRankingItem(group.Id, group.Name, order.IndexOf(me.MemberId) + 1, active.Count,
                points[me.MemberId].Points, leader.UserId == userId ? null : leader.Nickname));
            from ??= weekStart;
            to ??= weekEnd;
        }

        return items.Count > 0
            ? new WeeklyRankingData(from!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                to!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), items)
            : null;
    }

    public async Task<List<GroupWaitingData>> WaitingAsync(Guid userId)
    {
        var waiting = new List<GroupWaitingData>();

        foreach (var group in await _groups.ListForUserAsync(userId))
        {
            var views = await _groups.GetMemberViewsAsync(group.Id);
            var me = views.FirstOrDefault(x => x.UserId == userId && x.IsActive);
            if (me is null) continue;

            var standing = await _standings.ComputeAsync(group, views);
            if (standing.Mode != StreakMode.Collective || standing.ExpectedToday == 0) continue;

            if (standing.Members.GetValueOrDefault(me.MemberId) is { ExpectedToday: true, StudiedGroupToday: false })
            {
                waiting.Add(new GroupWaitingData(group.Id, group.Name, standing.ActiveToday, standing.ExpectedToday,
                    standing.CollectiveStreak ?? 0));
            }
        }

        return waiting;
    }

    public async Task<List<GroupStreakLine>> StreaksAsync(Guid userId)
    {
        var lines = new List<GroupStreakLine>();

        foreach (var group in await _groups.ListForUserAsync(userId))
        {
            var views = await _groups.GetMemberViewsAsync(group.Id);
            var me = views.FirstOrDefault(x => x.UserId == userId && x.IsActive);
            if (me is null) continue;

            var standing = await _standings.ComputeAsync(group, views);
            var mine = standing.Members.GetValueOrDefault(me.MemberId);
            lines.Add(standing.CollectiveStreak is { } collective
                ? new GroupStreakLine(group.Name, true, collective, standing.ActiveToday, standing.ExpectedToday, mine?.StudiedGroupToday ?? false)
                : new GroupStreakLine(group.Name, false, mine?.Streak ?? 0, 0, 0, mine?.StudiedToday ?? false));
        }

        return lines;
    }

    public async Task<HashSet<Guid>> ActiveGroupIdsAsync(Guid userId) =>
        (await _groups.ListForUserAsync(userId)).Select(x => x.Id).ToHashSet();

    private async Task<int> RankAsync(StudyGroup group, List<GroupMemberView> active, GroupMemberView me, DateOnly from, DateOnly to)
    {
        var points = await _standings.PointsAsync(group, active, from, to);
        var order = GroupScoring.Ranking(active.Select(x => (x.MemberId, points[x.MemberId].Points, points[x.MemberId].Days, x.Nickname ?? "")));
        return order.IndexOf(me.MemberId) + 1;
    }
}

using Application.Interfaces;
using Application.MaterialHistory;
using Application.Statistics;

namespace Application.Services;

public class MaterialDailyStatService : IMaterialDailyStatService
{
    // An event this close to the user's midnight can start the sitting the next day continues
    private static readonly TimeSpan NearMidnight = StudySessions.SessionGap;

    private readonly IMaterialHistoryRepository _repo;
    private readonly IUserTimeZoneProvider _timeZones;
    private readonly TimeProvider _time;

    public MaterialDailyStatService(IMaterialHistoryRepository repo, IUserTimeZoneProvider timeZones, TimeProvider time)
    {
        _repo = repo;
        _timeZones = timeZones;
        _time = time;
    }

    public async Task<List<MaterialDay>> ComputeAsync(Guid userId, Guid materialId, IReadOnlyCollection<DateOnly> dates)
    {
        if (dates.Count == 0) return [];

        var timeZone = await _timeZones.GetAsync(userId);
        return await ComputeAsync(userId, materialId, dates, timeZone);
    }

    public async Task<MaterialDay> TodayAsync(Guid userId, Guid materialId)
    {
        var timeZone = await _timeZones.GetAsync(userId);
        var today = UserTimeZone.LocalDate(_time.GetUtcNow().UtcDateTime, timeZone);

        return (await ComputeAsync(userId, materialId, [today], timeZone)).Single();
    }

    public async Task<RebuiltDays> RebuildTouchedAsync(DateTime since, bool recentDays = false)
    {
        var touched = await _repo.GetTouchedSinceAsync(since);
        var days = recentDays ? await _repo.GetDaysUpdatedSinceAsync(since) : [];
        var now = _time.GetUtcNow().UtcDateTime;
        var written = 0;
        var materials = new List<(Guid UserId, Guid MaterialId)>();

        foreach (var user in touched.Select(x => x.UserId).Concat(days.Select(x => x.UserId)).Distinct())
        {
            var timeZone = await _timeZones.GetAsync(user);

            var byMaterial = touched
                .Where(x => x.UserId == user)
                .SelectMany(x => DatesOf(x.MaterialId, x.At, timeZone))
                .Concat(days.Where(x => x.UserId == user).Select(x => (x.MaterialId, Date: x.LocalDate)))
                .GroupBy(x => x.MaterialId, x => x.Date);

            foreach (var material in byMaterial)
            {
                var computed = await ComputeAsync(user, material.Key, material.Distinct().ToList(), timeZone);
                materials.Add((user, material.Key));
                foreach (var day in computed)
                {
                    await _repo.SaveDayAsync(user, material.Key, day, now);
                    written++;
                }
            }
        }

        return new RebuiltDays(written, materials);
    }

    private async Task<List<MaterialDay>> ComputeAsync(
        Guid userId, Guid materialId, IReadOnlyCollection<DateOnly> dates, TimeZoneInfo timeZone)
    {
        var from = UserTimeZone.StartOfLocalDayUtc(dates.Min(), timeZone) - StudySessions.SessionGap;
        var to = UserTimeZone.EndOfLocalDayUtc(dates.Max(), timeZone);

        var stream = (await _repo.GetUserActivityAsync(userId, from, to)).Select(MaterialActivities.ToPoint).ToList();
        var items = await _repo.GetMasteryItemsAsync(materialId);
        var reviews = await _repo.GetItemReviewsAsync(materialId);

        return MaterialDays.Build(materialId, dates, timeZone, stream, items, reviews, _time.GetUtcNow().UtcDateTime);
    }

    // The day of the moment, and the next one when the moment is close to midnight
    private static IEnumerable<(Guid MaterialId, DateOnly Date)> DatesOf(Guid materialId, DateTime at, TimeZoneInfo timeZone)
    {
        var date = UserTimeZone.LocalDate(at, timeZone);
        yield return (materialId, date);

        if (UserTimeZone.EndOfLocalDayUtc(date, timeZone) - at <= NearMidnight)
            yield return (materialId, date.AddDays(1));
    }
}

using Application.Interfaces;
using Application.MaterialHistory;
using Application.Statistics;
using Domain.Entities;

namespace Application.Services;

// Gathers a period of the chosen materials from the same sources as the History tab: the stored days,
// today computed live, the words' FSRS log and the milestones. Recaps.Build does the counting
public class MaterialRecapService : IMaterialRecapService
{
    private readonly IMaterialHistoryRepository _history;
    private readonly IMilestoneRepository _milestones;
    private readonly IMaterialDailyStatService _days;
    private readonly IUserTimeZoneProvider _timeZones;
    private readonly TimeProvider _time;

    public MaterialRecapService(
        IMaterialHistoryRepository history,
        IMilestoneRepository milestones,
        IMaterialDailyStatService days,
        IUserTimeZoneProvider timeZones,
        TimeProvider time)
    {
        _history = history;
        _milestones = milestones;
        _days = days;
        _timeZones = timeZones;
        _time = time;
    }

    public async Task<DateOnly> TodayAsync(Guid userId) =>
        UserTimeZone.LocalDate(_time.GetUtcNow().UtcDateTime, await _timeZones.GetAsync(userId));

    public async Task<MaterialRecap> BuildAsync(Guid userId, IReadOnlyList<Guid> materialIds, RecapPeriod period)
    {
        var timeZone = await _timeZones.GetAsync(userId);
        var today = UserTimeZone.LocalDate(_time.GetUtcNow().UtcDateTime, timeZone);

        var days = new List<MaterialDay>();
        var wordReviews = new List<ItemReview>();
        var milestonesAt = new List<DateTime>();

        foreach (var materialId in materialIds)
        {
            // Stored days, with today live: the job may be a quarter of an hour behind
            days.AddRange((await _history.GetDaysAsync(userId, materialId))
                .Where(x => period.Contains(x.LocalDate) && x.LocalDate != today)
                .Select(ToDay));
            if (period.Contains(today)) days.Add(await _days.TodayAsync(userId, materialId));

            var words = (await _history.GetMasteryItemsAsync(materialId)).Where(x => x.IsWord).Select(x => x.ItemId).ToHashSet();
            wordReviews.AddRange((await _history.GetItemReviewsAsync(materialId)).Where(x => words.Contains(x.ItemId)));

            milestonesAt.AddRange((await _milestones.GetAsync(userId, materialId)).Select(x => x.AchievedAt));
        }

        var facts = Recaps.Build(period, timeZone, days, wordReviews, milestonesAt);
        var named = new[] { facts.MostReviewedWord?.EntryId, facts.HardestWord?.EntryId }.OfType<Guid>().Distinct().ToList();
        var entries = named.Count == 0 ? [] : (await _history.GetWordsAsync(named)).ToDictionary(x => x.Id);

        return new MaterialRecap(facts, entries);
    }

    private static MaterialDay ToDay(MaterialDailyStat x) => new(
        x.LocalDate, x.Events, x.ActiveSeconds, x.Sessions, x.QuestionsAnswered, x.QuestionsCorrect, x.CardsReviewed,
        x.CardsRemembered, x.WordsAdded, x.WordsLearned, x.EssaysChecked, x.MasteryPercent);
}

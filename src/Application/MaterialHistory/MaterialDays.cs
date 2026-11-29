using Application.Statistics;
using Domain.Utility.Activity;

namespace Application.MaterialHistory;

// A day of a material in the user's calendar
public sealed record MaterialDay(
    DateOnly Date,
    // Everything done on the material that day, of any kind
    int Events,
    int ActiveSeconds,
    int Sessions,
    int QuestionsAnswered,
    int QuestionsCorrect,
    int CardsReviewed,
    int CardsRemembered,
    int WordsAdded,
    int WordsLearned,
    int EssaysChecked,
    // At the end of the day, or now for today
    double MasteryPercent)
{
    // Nothing happened on the material that day: the daily stats keep no row for it
    public bool IsEmpty => Events == 0 && WordsLearned == 0;
}

// Builds days of one material from the user's activity and the FSRS logs of the material. Pure, so the
// daily job and the live "today" give the same numbers from the same data
public static class MaterialDays
{
    // stream: all the user's events (every material) from SessionGap before the first day to the end of the last
    public static List<MaterialDay> Build(
        Guid materialId,
        IEnumerable<DateOnly> dates,
        TimeZoneInfo timeZone,
        IReadOnlyList<ActivityPoint> stream,
        IReadOnlyList<MasteryItem> items,
        IReadOnlyList<ItemReview> reviews,
        DateTime utcNow)
    {
        var ordered = stream.OrderBy(x => x.At).ToList();
        var earned = StudySessions.Earned(ordered);

        var own = ordered
            .Select((point, i) => (Point: point, Earned: earned[i], Date: UserTimeZone.LocalDate(point.At, timeZone)))
            .Where(x => x.Point.MaterialId == materialId)
            .ToList();
        var byDate = own.ToLookup(x => x.Date);

        // A sitting belongs to the day it started on; its minutes to the days they were spent on
        var sessionsByDate = StudySessions.Sessions(own.Select(x => x.Point))
            .ToLookup(x => UserTimeZone.LocalDate(x.Start, timeZone));

        var timelines = items.Select(item => (Item: item, Timeline: MaterialMastery.Timeline(item, reviews))).ToList();
        var learnedByDate = timelines
            .Where(x => x.Item.IsWord)
            .Select(x => MaterialMastery.LearnedAt(x.Timeline))
            .OfType<DateTime>()
            .ToLookup(x => UserTimeZone.LocalDate(x, timeZone));

        return dates
            .Distinct()
            .Order()
            .Select(date =>
            {
                var day = byDate[date].ToList();
                var endOfDay = UserTimeZone.EndOfLocalDayUtc(date, timeZone);
                var questions = day.Where(x => x.Point.Type is MaterialActivityType.QuestionAnswered
                    or MaterialActivityType.QuestionReviewed).ToList();
                var cards = day.Where(x => x.Point.Type == MaterialActivityType.FlashcardReviewed).ToList();

                return new MaterialDay(
                    Date: date,
                    Events: day.Count,
                    ActiveSeconds: (int)Math.Round(day.Sum(x => x.Earned.TotalSeconds)),
                    Sessions: sessionsByDate[date].Count(),
                    QuestionsAnswered: questions.Count,
                    QuestionsCorrect: questions.Count(x => x.Point.Correct == true),
                    CardsReviewed: cards.Count,
                    CardsRemembered: cards.Count(x => x.Point.Correct == true),
                    WordsAdded: day.Count(x => x.Point.Type == MaterialActivityType.WordAdded),
                    WordsLearned: learnedByDate[date].Count(),
                    EssaysChecked: day.Count(x => x.Point.Type == MaterialActivityType.EssayChecked),
                    MasteryPercent: MaterialMastery.PercentAt(timelines, endOfDay < utcNow ? endOfDay : utcNow));
            })
            .ToList();
    }
}

using Application.Statistics;

namespace Application.MaterialHistory;

public enum RecapKind
{
    Month,
    Year,
}

// A calendar month ("2026-11") or year ("2026") in the user's own calendar
public sealed record RecapPeriod(RecapKind Kind, DateOnly From, DateOnly To)
{
    public string Code => Kind == RecapKind.Month ? From.ToString("yyyy-MM") : From.ToString("yyyy");

    public bool Contains(DateOnly date) => date >= From && date <= To;

    public static RecapPeriod? Parse(RecapKind kind, string? code)
    {
        var value = code?.Trim() ?? "";
        if (kind == RecapKind.Month
            && value.Length == 7 && int.TryParse(value[..4], out var year) && value[4] == '-'
            && int.TryParse(value[5..], out var month) && month is >= 1 and <= 12 && year is >= 2000 and <= 9999)
        {
            var from = new DateOnly(year, month, 1);
            return new RecapPeriod(kind, from, from.AddMonths(1).AddDays(-1));
        }

        if (kind == RecapKind.Year && value.Length == 4 && int.TryParse(value, out var onlyYear) && onlyYear is >= 2000 and <= 9999)
            return new RecapPeriod(kind, new DateOnly(onlyYear, 1, 1), new DateOnly(onlyYear, 12, 31));

        return null;
    }
}

public sealed record RecapWord(Guid EntryId, int Answers, int Misses);

// What a period of study on some materials came to. Every number reads the same definitions as the
// History tab: the stored days (MaterialDays) and the FSRS log (HistoryInsights)
public sealed record RecapFacts(
    RecapPeriod Period,
    int ActiveSeconds,
    int Sessions,
    int ActiveDays,
    int LongestStreakDays,
    int WordsLearned,
    int WordsAdded,
    int Answers,
    int MilestonesReached,
    RecapWord? MostReviewedWord,
    RecapWord? HardestWord);

public static class Recaps
{
    // days: the days of every chosen material; wordReviews: their words' FSRS log;
    // milestonesAt: when their milestones were reached
    public static RecapFacts Build(
        RecapPeriod period,
        TimeZoneInfo timeZone,
        IEnumerable<MaterialDay> days,
        IEnumerable<ItemReview> wordReviews,
        IEnumerable<DateTime> milestonesAt)
    {
        var inPeriod = days.Where(x => period.Contains(x.Date) && !x.IsEmpty).ToList();
        var studyDays = inPeriod.Where(x => x.Events > 0).Select(x => x.Date).ToHashSet();

        var reviews = wordReviews
            .Where(x => period.Contains(UserTimeZone.LocalDate(x.ReviewedAt, timeZone)))
            .ToList();
        var answered = reviews
            .Where(x => FlashcardAnswers.FromRating(x.Rating) is not null)
            .GroupBy(x => x.ItemId)
            .Select(g => new RecapWord(g.Key, g.Count(), g.Count(x => FlashcardAnswers.FromRating(x.Rating) == FlashcardAnswer.DontKnow)))
            .ToList();

        // Ties go to the word missed less, then the same one every time
        var mostReviewed = answered
            .OrderByDescending(x => x.Answers)
            .ThenBy(x => x.Misses)
            .ThenBy(x => x.EntryId)
            .FirstOrDefault();
        var hardest = HistoryInsights.HardestWords(reviews).FirstOrDefault() is { } hard
            ? new RecapWord(hard.EntryId, hard.Answers, hard.Misses)
            : null;

        return new RecapFacts(
            period,
            inPeriod.Sum(x => x.ActiveSeconds),
            inPeriod.Sum(x => x.Sessions),
            studyDays.Count,
            StudyCalendar.Streak(studyDays, period.To).Longest,
            inPeriod.Sum(x => x.WordsLearned),
            inPeriod.Sum(x => x.WordsAdded),
            inPeriod.Sum(x => x.QuestionsAnswered + x.CardsReviewed),
            milestonesAt.Count(x => period.Contains(UserTimeZone.LocalDate(x, timeZone))),
            mostReviewed,
            hardest);
    }
}

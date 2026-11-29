using Application.Interfaces;
using Application.MaterialHistory;
using Application.ShareCards;
using Application.ShareCards.Templates;
using Domain.Entities;
using Domain.Utility.Flashcard;
using Domain.Utility.Review;
using Domain.Utility.Share;
using Shouldly;

namespace UnitTests.ShareCards;

public class RecapTests
{
    private static readonly TimeZoneInfo Oslo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Oslo");
    private static readonly RecapPeriod November = RecapPeriod.Parse(RecapKind.Month, "2026-11")!;

    private static MaterialDay Day(int month, int day, int seconds = 600, int sessions = 1, int learned = 0, int added = 0, int answers = 4) =>
        new(new DateOnly(2026, month, day), Events: answers + added, ActiveSeconds: seconds, Sessions: sessions,
            QuestionsAnswered: answers, QuestionsCorrect: answers, CardsReviewed: 0, CardsRemembered: 0,
            WordsAdded: added, WordsLearned: learned, EssaysChecked: 0, MasteryPercent: 0);

    private static IEnumerable<ItemReview> Reviews(Guid word, DateTime at, params ReviewRating[] ratings) =>
        ratings.Select((rating, i) => new ItemReview(word, Guid.NewGuid(), at.AddMinutes(i), rating, FlashcardState.Review, 1));

    [Theory]
    [InlineData(RecapKind.Month, "2026-11", "2026-11-01", "2026-11-30")]
    [InlineData(RecapKind.Month, "2024-02", "2024-02-01", "2024-02-29")]
    [InlineData(RecapKind.Year, "2026", "2026-01-01", "2026-12-31")]
    public void Period_ParsesTheCalendar(RecapKind kind, string code, string from, string to)
    {
        var period = RecapPeriod.Parse(kind, code)!;

        (period.From, period.To, period.Code).ShouldBe((DateOnly.Parse(from), DateOnly.Parse(to), code));
    }

    [Theory]
    [InlineData(RecapKind.Month, "2026-13")]
    [InlineData(RecapKind.Month, "2026")]
    [InlineData(RecapKind.Year, "2026-11")]
    [InlineData(RecapKind.Year, "1999")]
    [InlineData(RecapKind.Month, null)]
    public void Period_RefusesWhatIsNotOne(RecapKind kind, string? code)
    {
        RecapPeriod.Parse(kind, code).ShouldBeNull();
    }

    [Fact]
    public void Facts_CountOnlyThePeriod_AcrossMaterials()
    {
        var days = new[]
        {
            Day(10, 31, seconds: 9999), // October: not in it
            Day(11, 1, learned: 3, added: 10),
            Day(11, 2),
            Day(11, 3),
            Day(11, 3, seconds: 300), // a second material on the same day
            Day(11, 10, learned: 2),
        };

        var facts = Recaps.Build(November, Oslo, days, [], []);

        facts.ActiveSeconds.ShouldBe(600 * 4 + 300);
        facts.Sessions.ShouldBe(5);
        facts.ActiveDays.ShouldBe(4);
        facts.LongestStreakDays.ShouldBe(3);
        facts.WordsLearned.ShouldBe(5);
        facts.WordsAdded.ShouldBe(10);
        facts.Answers.ShouldBe(20); // answers of the days; words added are not answers
    }

    [Fact]
    public void Words_MostReviewedAndHardest_InTheUsersCalendar()
    {
        var often = Guid.NewGuid();
        var hard = Guid.NewGuid();
        var lastNight = Guid.NewGuid();
        var reviews = Reviews(often, new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc),
                ReviewRating.Good, ReviewRating.Good, ReviewRating.Good, ReviewRating.Good, ReviewRating.Again)
            .Concat(Reviews(hard, new DateTime(2026, 11, 6, 10, 0, 0, DateTimeKind.Utc),
                ReviewRating.Again, ReviewRating.Again, ReviewRating.Good))
            // 23:30 UTC on 31 October is already November in Oslo; 30 November 23:30 UTC is December there
            .Concat(Reviews(lastNight, new DateTime(2026, 10, 31, 23, 30, 0, DateTimeKind.Utc), ReviewRating.Again))
            .Concat(Reviews(hard, new DateTime(2026, 11, 30, 23, 30, 0, DateTimeKind.Utc),
                ReviewRating.Again, ReviewRating.Again, ReviewRating.Again, ReviewRating.Again, ReviewRating.Again, ReviewRating.Again));

        var facts = Recaps.Build(November, Oslo, [], reviews, []);

        facts.MostReviewedWord.ShouldBe(new RecapWord(often, 5, 1));
        facts.HardestWord.ShouldBe(new RecapWord(hard, 3, 2));
    }

    [Fact]
    public void Milestones_OfThePeriodOnly()
    {
        var facts = Recaps.Build(November, Oslo, [], [],
        [
            new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc),
        ]);

        facts.MilestonesReached.ShouldBe(2);
    }

    [Fact]
    public void RecapCard_ShowsOnlyWhatIsTurnedOn_AndNamesWordsByTheirTerm()
    {
        var word = new DictionaryEntry { Id = Guid.NewGuid(), Term = "kjærlighet", Translation = "любов", CreatedAt = DateTime.UtcNow };
        var facts = new RecapFacts(November, 7 * 3600, 12, 9, 4, 30, 40, 200, 3, new RecapWord(word.Id, 17, 2), new RecapWord(word.Id, 9, 6));
        var recap = new RecapInput(new MaterialRecap(facts, new Dictionary<Guid, DictionaryEntry> { [word.Id] = word }), ["Norsk", "Grammar"]);
        var visibility = new HistoryVisibility(new HashSet<HistoryMetric>
        {
            HistoryMetric.TimeSpent, HistoryMetric.HardestWord, HistoryMetric.Wreath,
        }, HideExactNumbers: false);

        var snapshot = new MonthlyRecapTemplate().Build(new CardInput([], visibility, null, null, "ABCDEFGH", DateTime.UtcNow, recap));

        snapshot.Materials.ShouldBeEmpty(); // titles were not turned on
        snapshot.Recap!.Period.ShouldBe("2026-11");
        snapshot.Recap.Metrics.ShouldBe([new CardMetric(HistoryMetric.TimeSpent, new MetricValue(7 * 3600, null))]);
        snapshot.Recap.MostReviewedWord.ShouldBeNull();
        snapshot.Recap.HardestWord.ShouldBe(new CardWord("kjærlighet", new MetricValue(9, null), new MetricValue(6, null)));
        snapshot.Recap.Wreath!.Leaves.ShouldBe(3);
    }

    [Fact]
    public void YearRecap_IsTheSamePipeline()
    {
        var year = RecapPeriod.Parse(RecapKind.Year, "2026")!;
        var facts = Recaps.Build(year, Oslo, [Day(1, 5), Day(11, 3), Day(12, 31)], [], []);
        var recap = new RecapInput(new MaterialRecap(facts, new Dictionary<Guid, DictionaryEntry>()), ["Norsk"]);
        var visibility = new HistoryVisibility(new HashSet<HistoryMetric> { HistoryMetric.ActiveDays, HistoryMetric.MaterialTitle }, false);

        var snapshot = new YearRecapTemplate().Build(new CardInput([], visibility, null, null, "ABCDEFGH", DateTime.UtcNow, recap));

        snapshot.Template.ShouldBe(ShareCardTemplate.YearRecap);
        snapshot.Recap!.Kind.ShouldBe(RecapKind.Year);
        snapshot.Recap.Metrics.Single().Now.ShouldBe(new MetricValue(3, null));
        snapshot.Materials.Single().Title.ShouldBe("Norsk");
    }
}

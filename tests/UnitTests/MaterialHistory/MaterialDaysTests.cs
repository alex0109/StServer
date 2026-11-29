using Application.MaterialHistory;
using Domain.Utility.Activity;
using Domain.Utility.Flashcard;
using Domain.Utility.Review;
using Shouldly;

namespace UnitTests.MaterialHistory;

public class MaterialMasteryTests
{
    private static readonly DateTime T0 = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);

    private static MasteryItem Word(FlashcardState? state = null, double? stability = null, DateTime? createdAt = null) =>
        new(Guid.NewGuid(), true, 1, createdAt ?? T0.AddDays(-1), state, stability);

    private static ItemReview Review(MasteryItem item, double days, FlashcardState prevState, double prevStability,
        ReviewRating rating = ReviewRating.Good) =>
        new(item.ItemId, Guid.NewGuid(), T0.AddDays(days), rating, prevState, prevStability);

    [Theory]
    [InlineData(FlashcardState.Review, 7, true)]
    [InlineData(FlashcardState.Review, 6.9, false)]
    [InlineData(FlashcardState.Relearning, 30, false)]
    [InlineData(FlashcardState.Learning, 10, false)]
    public void Mastered_IsReviewStateWithAWeekOfStability(FlashcardState state, double stability, bool mastered)
    {
        MaterialMastery.IsMastered(state, stability).ShouldBe(mastered);
    }

    [Fact]
    public void Timeline_TheStateAfterAReview_IsWhatTheNextOneStartedFrom()
    {
        var word = Word(FlashcardState.Review, 12);
        var reviews = new[]
        {
            Review(word, 2, FlashcardState.Learning, 0.6),
            Review(word, 0, FlashcardState.New, 0),
            Review(word, 1, FlashcardState.Learning, 0.4),
        };

        var timeline = MaterialMastery.Timeline(word, reviews);

        timeline.Select(x => (x.State, x.Stability)).ShouldBe(
        [
            (FlashcardState.Learning, 0.4),
            (FlashcardState.Learning, 0.6),
            // The last review left the card as it is now
            (FlashcardState.Review, 12),
        ]);
    }

    [Fact]
    public void LearnedAt_IsTheFirstTimeTheBarWasReached_AndStaysAfterForgetting()
    {
        var word = Word(FlashcardState.Relearning, 2);
        var reviews = new[]
        {
            Review(word, 0, FlashcardState.New, 0),
            Review(word, 5, FlashcardState.Review, 8),          // learned by day 0's review
            Review(word, 20, FlashcardState.Review, 15, ReviewRating.Again),
        };

        var timeline = MaterialMastery.Timeline(word, reviews);

        MaterialMastery.LearnedAt(timeline).ShouldBe(T0);
    }

    [Fact]
    public void Percent_WeighsQuestionsByDifficulty_AndCountsWhatWasNeverStudied()
    {
        var hardQuestion = new MasteryItem(Guid.NewGuid(), false, 3, T0.AddDays(-1), FlashcardState.Review, 20);
        var word = Word();
        var later = Word(FlashcardState.Review, 30, createdAt: T0.AddDays(10));
        var reviews = new[] { Review(hardQuestion, 0, FlashcardState.New, 0) };
        var items = new[] { hardQuestion, word, later }
            .Select(x => (x, MaterialMastery.Timeline(x, reviews)))
            .ToList();

        // 3 of 4 weight mastered; the word made later doesn't exist yet
        MaterialMastery.PercentAt(items, T0.AddDays(1)).ShouldBe(75);
        // Before the review nothing was mastered
        MaterialMastery.PercentAt(items, T0).ShouldBe(0);
        MaterialMastery.PercentAt([], T0).ShouldBe(0);
    }
}

public class MaterialDaysTests
{
    private static readonly TimeZoneInfo Oslo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Oslo");
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static ActivityPoint Card(Guid material, DateTime at, bool correct = true, DateTime? startedAt = null) =>
        new(material, MaterialActivityType.FlashcardReviewed, at, startedAt, correct);

    private static List<MaterialDay> Build(IEnumerable<DateOnly> dates, IReadOnlyList<ActivityPoint> stream,
        IReadOnlyList<MasteryItem>? items = null, IReadOnlyList<ItemReview>? reviews = null) =>
        MaterialDays.Build(A, dates, Oslo, stream, items ?? [], reviews ?? [], Now);

    [Fact]
    public void ASittingAcrossMidnight_IsCountedOnTheDayItStarted_ItsMinutesWhereTheyWereSpent()
    {
        // 23:50 and 00:05 in Oslo (UTC+1 in November)
        var start = new DateTime(2026, 11, 10, 22, 50, 0, DateTimeKind.Utc);
        var stream = new[]
        {
            Card(A, start, startedAt: start.AddMinutes(-2)),
            Card(A, start.AddMinutes(15)),
        };

        var days = Build([new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 11)], stream);

        days[0].Sessions.ShouldBe(1);
        days[0].ActiveSeconds.ShouldBe(120);
        days[0].CardsReviewed.ShouldBe(1);
        days[1].Sessions.ShouldBe(0);
        // 15 minutes of pause, of which five count, on the day they were spent
        days[1].ActiveSeconds.ShouldBe(300);
        days[1].CardsReviewed.ShouldBe(1);
    }

    [Fact]
    public void TheClockGoingBack_DoesNotStretchOrShrinkTheTime()
    {
        // 25 October 2026: Oslo goes from 03:00 summer time back to 02:00 at 01:00 UTC.
        // 02:58 summer time, then 02:01 winter time: three real minutes, the wall clock went back
        var before = new DateTime(2026, 10, 25, 0, 58, 0, DateTimeKind.Utc);
        var stream = new[]
        {
            Card(A, before, startedAt: before.AddMinutes(-1)),
            Card(A, before.AddMinutes(3)),
        };

        var day = Build([new DateOnly(2026, 10, 25)], stream).Single();

        day.ActiveSeconds.ShouldBe(60 + 180);
        day.Sessions.ShouldBe(1);
        day.CardsReviewed.ShouldBe(2);
    }

    [Fact]
    public void TheUsersDay_DecidesTheDate_NotUtc()
    {
        // 23:30 UTC on the 10th is already the 11th in Oslo
        var stream = new[] { Card(A, new DateTime(2026, 11, 10, 23, 30, 0, DateTimeKind.Utc)) };

        var days = Build([new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 11)], stream);

        days[0].IsEmpty.ShouldBeTrue();
        days[1].CardsReviewed.ShouldBe(1);
    }

    [Fact]
    public void OtherMaterials_ShareTheTimeLine_ButOnlyThisOnesEventsCount()
    {
        var at = new DateTime(2026, 11, 12, 10, 0, 0, DateTimeKind.Utc);
        var stream = new[]
        {
            Card(A, at, startedAt: at.AddMinutes(-1)),
            Card(B, at.AddMinutes(1)),
            Card(A, at.AddMinutes(2), correct: false),
            new ActivityPoint(A, MaterialActivityType.QuestionReviewed, at.AddMinutes(3), null, true),
            new ActivityPoint(A, MaterialActivityType.WordAdded, at.AddMinutes(4), null, null),
            new ActivityPoint(A, MaterialActivityType.EssayChecked, at.AddMinutes(5), null, null),
        };

        var day = Build([new DateOnly(2026, 11, 12)], stream).Single();

        day.Events.ShouldBe(5);
        // 1 (before the first) + 1 (after B's) + 1 + 1 + 1; B's minute is B's
        day.ActiveSeconds.ShouldBe(5 * 60);
        day.CardsReviewed.ShouldBe(2);
        day.CardsRemembered.ShouldBe(1);
        day.QuestionsAnswered.ShouldBe(1);
        day.QuestionsCorrect.ShouldBe(1);
        day.WordsAdded.ShouldBe(1);
        day.EssaysChecked.ShouldBe(1);
    }

    [Fact]
    public void WordsLearned_AndMastery_ComeFromTheFsrsLog()
    {
        var word = new MasteryItem(Guid.NewGuid(), true, 1, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), FlashcardState.Review, 9);
        var other = new MasteryItem(Guid.NewGuid(), true, 1, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), null, null);
        // The one review, at 10:00 UTC on the 12th, left the card mastered
        var reviewedAt = new DateTime(2026, 11, 12, 10, 0, 0, DateTimeKind.Utc);
        var reviews = new[] { new ItemReview(word.ItemId, Guid.NewGuid(), reviewedAt, ReviewRating.Good, FlashcardState.Review, 3) };

        var days = Build([new DateOnly(2026, 11, 11), new DateOnly(2026, 11, 12)], [Card(A, reviewedAt)], [word, other], reviews);

        days[0].MasteryPercent.ShouldBe(0);
        days[0].IsEmpty.ShouldBeTrue();
        days[1].WordsLearned.ShouldBe(1);
        days[1].MasteryPercent.ShouldBe(50);
    }

    [Fact]
    public void SameInput_SameDays()
    {
        var at = new DateTime(2026, 11, 12, 10, 0, 0, DateTimeKind.Utc);
        var stream = new[] { Card(A, at, startedAt: at.AddMinutes(-3)), Card(A, at.AddMinutes(1)) };

        Build([new DateOnly(2026, 11, 12)], stream).ShouldBe(Build([new DateOnly(2026, 11, 12)], stream.Reverse().ToList()));
    }
}

using Application.MaterialHistory;
using Domain.Utility.Flashcard;
using Domain.Utility.Review;
using Shouldly;

namespace UnitTests.MaterialHistory;

public class HistoryInsightsTests
{
    private static readonly DateTime T0 = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);

    private static IEnumerable<ItemReview> Answers(Guid word, params ReviewRating[] ratings) =>
        ratings.Select((r, i) => new ItemReview(word, Guid.NewGuid(), T0.AddMinutes(i), r, FlashcardState.Review, 1));

    [Fact]
    public void HardestWords_NeedThreeAnswers_AndAMiss()
    {
        var twice = Guid.NewGuid();
        var neverMissed = Guid.NewGuid();
        var hard = Guid.NewGuid();
        var harder = Guid.NewGuid();
        var reviews = Answers(twice, ReviewRating.Again, ReviewRating.Again)
            .Concat(Answers(neverMissed, ReviewRating.Good, ReviewRating.Hard, ReviewRating.Easy))
            .Concat(Answers(hard, ReviewRating.Again, ReviewRating.Good, ReviewRating.Good, ReviewRating.Good))
            // Same one miss in fewer answers is harder; a reset is not an answer
            .Concat(Answers(harder, ReviewRating.Again, ReviewRating.Good, ReviewRating.Manual, ReviewRating.Good));

        var hardest = HistoryInsights.HardestWords(reviews);

        hardest.ShouldBe([new HardWord(harder, 1, 3), new HardWord(hard, 1, 4)]);
    }

    [Fact]
    public void HardestWords_AtMostFive_MostMissesFirst()
    {
        var reviews = Enumerable.Range(1, 7).SelectMany(misses =>
            Answers(Guid.NewGuid(), Enumerable.Repeat(ReviewRating.Again, misses).Append(ReviewRating.Good).Append(ReviewRating.Good).ToArray()));

        var hardest = HistoryInsights.HardestWords(reviews);

        hardest.Select(x => x.Misses).ShouldBe([7, 6, 5, 4, 3]);
    }

    [Fact]
    public void Essay_UniqueWords_IgnoreCaseAndPunctuation()
    {
        var text = HistoryInsights.Essay("Jeg bor i Oslo. Oslo er stor, og jeg liker «Oslo» — veldig!");

        // "— " is not a word, so 12 words; jeg, bor, i, oslo, er, stor, og, liker, veldig
        text.WordCount.ShouldBe(12);
        text.UniqueWords.ShouldBe(9);
    }

    [Fact]
    public void Options_PreviewUsersSeeTheFeatureWhileItIsOff()
    {
        var preview = Guid.NewGuid();
        var options = new MaterialHistoryOptions { PreviewUserIds = [preview] };

        options.IsOnFor(preview).ShouldBeTrue();
        options.CardsOnFor(preview).ShouldBeTrue();
        options.IsOnFor(Guid.NewGuid()).ShouldBeFalse();

        var on = new MaterialHistoryOptions { Enabled = true };
        on.IsOnFor(Guid.NewGuid()).ShouldBeTrue();
        on.CardsOnFor(Guid.NewGuid()).ShouldBeFalse();
    }
}

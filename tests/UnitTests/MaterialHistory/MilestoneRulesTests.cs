using Application.Interfaces;
using Application.MaterialHistory;
using Application.MaterialHistory.Milestones;
using Application.MaterialHistory.Milestones.Rules;
using Application.Services;
using Domain.Entities;
using Domain.Utility.Activity;
using Domain.Utility.Flashcard;
using Domain.Utility.Milestone;
using Domain.Utility.Review;
using Moq;
using Shouldly;

namespace UnitTests.MaterialHistory;

public class MilestoneRulesTests
{
    private static readonly TimeZoneInfo Oslo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Oslo");
    private static readonly Guid M = Guid.NewGuid();
    // Noon in Oslo on 1 November
    private static readonly DateTime Day0 = new(2026, 11, 1, 11, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2027, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static ActivityPoint At(MaterialActivityType type, DateTime at, Guid? item = null) =>
        new(M, type, at, null, true, item);

    private static ActivityPoint Card(int day, int minute = 0) =>
        At(MaterialActivityType.FlashcardReviewed, Day0.AddDays(day).AddMinutes(minute));

    private static MilestoneContext Context(IEnumerable<ActivityPoint> events,
        IReadOnlyList<MasteryItem>? items = null, IReadOnlyList<ItemReview>? reviews = null) =>
        MilestoneContext.Build(M, Oslo, Now, events, items ?? [], reviews ?? []);

    private static List<MilestoneAward> Run(IMilestoneRule rule, MilestoneContext context) => rule.Evaluate(context).ToList();

    [Fact]
    public void FirstSession_IsTheFirstAnswer_NotTheFirstWordTypedIn()
    {
        var context = Context([At(MaterialActivityType.WordAdded, Day0), Card(1), Card(2)]);

        Run(new FirstSessionRule(), context).ShouldBe([new MilestoneAward(MilestoneType.FirstSession, 1, Day0.AddDays(1))]);
        Run(new FirstSessionRule(), Context([At(MaterialActivityType.WordAdded, Day0)])).ShouldBeEmpty();
    }

    [Fact]
    public void ActiveDays_CountsDaysNotEvents_AndNotStatusChanges()
    {
        // Seven days, two answers on the first; finishing the material on an eighth day is not study
        var events = Enumerable.Range(0, 7).Select(d => Card(d * 2)).Append(Card(0, 5))
            .Append(At(MaterialActivityType.MaterialCompleted, Day0.AddDays(30)));

        var awards = Run(new ActiveDaysRule(), Context(events));

        awards.ShouldBe([new MilestoneAward(MilestoneType.ActiveDays, 7, Day0.AddDays(12))]);
    }

    [Fact]
    public void WordsAdded_StepIsTheNthWord()
    {
        var words = Enumerable.Range(0, 120).Select(i => At(MaterialActivityType.WordAdded, Day0.AddMinutes(i), Guid.NewGuid()));

        var awards = Run(new WordsAddedRule(), Context(words));

        awards.Select(x => (x.Threshold, x.AchievedAt)).ShouldBe([(50, Day0.AddMinutes(49)), (100, Day0.AddMinutes(99))]);
    }

    [Fact]
    public void WordsLearned_ComesFromTheFsrsLog()
    {
        // 50 words, each learned by one review that left it in Review with a week of stability
        var items = Enumerable.Range(0, 50)
            .Select(_ => new MasteryItem(Guid.NewGuid(), true, 1, Day0.AddDays(-1), FlashcardState.Review, 8))
            .ToList();
        var reviews = items.Select((x, i) => new ItemReview(x.ItemId, Guid.NewGuid(), Day0.AddHours(i), ReviewRating.Good,
            FlashcardState.Review, 3)).ToList();

        var awards = Run(new WordsLearnedRule(), Context([Card(0)], items, reviews));

        awards.ShouldBe([new MilestoneAward(MilestoneType.WordsLearned, 50, Day0.AddHours(49))]);
    }

    [Fact]
    public void Essays_AreDifferentEssays_NotChecks()
    {
        var first = Guid.NewGuid();
        var events = new[]
        {
            At(MaterialActivityType.EssayChecked, Day0, first),
            At(MaterialActivityType.EssayChecked, Day0.AddDays(1), first),
        }.Concat(Enumerable.Range(2, 4).Select(d => At(MaterialActivityType.EssayChecked, Day0.AddDays(d), Guid.NewGuid())));

        var awards = Run(new EssaysRule(), Context(events));

        // Five different essays: the first one checked twice counts once
        awards.Select(x => (x.Threshold, x.AchievedAt)).ShouldBe([(1, Day0), (5, Day0.AddDays(5))]);
    }

    [Fact]
    public void Mastery_IsTheFirstDayEndingAboveTheShare()
    {
        // Two equal words; one is mastered by a review on day 2, so that day ends at 50%
        var learned = new MasteryItem(Guid.NewGuid(), true, 1, Day0.AddDays(-1), FlashcardState.Review, 10);
        var other = new MasteryItem(Guid.NewGuid(), true, 1, Day0.AddDays(-1), null, null);
        var reviews = new[] { new ItemReview(learned.ItemId, Guid.NewGuid(), Day0.AddDays(2), ReviewRating.Good, FlashcardState.Review, 4) };

        var awards = Run(new MasteryRule(), Context([Card(0), Card(2), Card(2, 10)], [learned, other], reviews));

        awards.Select(x => (x.Threshold, x.AchievedAt)).ShouldBe(
        [
            (25, Day0.AddDays(2).AddMinutes(10)),
            (50, Day0.AddDays(2).AddMinutes(10)),
        ]);
    }

    [Fact]
    public void Streak_IsARecord_EachStepOnceOnTheDayItWasFirstReached()
    {
        // 3 days in a row, a gap, then 7 in a row
        var days = new[] { 0, 1, 2, 5, 6, 7, 8, 9, 10, 11 };

        var awards = Run(new StreakRule(), Context(days.Select(d => Card(d))));

        awards.Select(x => (x.Threshold, x.AchievedAt)).ShouldBe([(3, Day0.AddDays(2)), (7, Day0.AddDays(11))]);
    }

    [Fact]
    public void Returned_AfterFourteenDaysOff_EveryTime()
    {
        // 13 days off is not a break; 14 is; and once more later
        var events = new[] { Card(0), Card(14), Card(29), Card(29, 30), Card(60) };

        var awards = Run(new ReturnedRule(), Context(events));

        awards.Select(x => x.AchievedAt).ShouldBe([Day0.AddDays(29), Day0.AddDays(60)]);
        awards.Select(x => x.Threshold).ShouldBe([
            DateOnly.FromDateTime(Day0.AddDays(29)).DayNumber,
            DateOnly.FromDateTime(Day0.AddDays(60)).DayNumber,
        ]);
    }

    [Fact]
    public void Completed_IsTheFirstFinish_ReopeningDoesNotRepeatIt()
    {
        var events = new[]
        {
            Card(0),
            At(MaterialActivityType.MaterialCompleted, Day0.AddDays(3)),
            At(MaterialActivityType.MaterialReopened, Day0.AddDays(4)),
            At(MaterialActivityType.MaterialCompleted, Day0.AddDays(5)),
        };

        Run(new CompletedRule(), Context(events)).ShouldBe([new MilestoneAward(MilestoneType.Completed, 1, Day0.AddDays(3))]);
    }

    [Fact]
    public void Days_FollowTheUsersCalendar()
    {
        // 23:30 UTC on 1 November is the 2nd in Oslo: two cards, one day apart there, not the same UTC day
        var context = Context([Card(0), At(MaterialActivityType.FlashcardReviewed, new DateTime(2026, 11, 1, 23, 30, 0, DateTimeKind.Utc))]);

        context.Days.Select(x => x.Date).ShouldBe([new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 2)]);
    }
}

public class WreathTests
{
    private static MaterialMilestone Milestone(MilestoneType type, int threshold = 1) => new()
    {
        Id = Guid.NewGuid(), Type = type, Threshold = threshold, AchievedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
    };

    [Fact]
    public void EveryMilestoneIsALeaf_FinishingClosesIt()
    {
        var wreath = Wreath.Of([Milestone(MilestoneType.FirstSession), Milestone(MilestoneType.Streak, 3), Milestone(MilestoneType.Completed)]);

        wreath.ShouldBe(new WreathState(2, Wreath.MaxLeaves, IsClosed: true, HasGoldLeaf: false));
    }

    [Fact]
    public void Leaves_StopAtTheMaximum()
    {
        var wreath = Wreath.Of(Enumerable.Range(1, 40).Select(i => Milestone(MilestoneType.Returned, i)));

        wreath.Leaves.ShouldBe(Wreath.MaxLeaves);
        wreath.IsClosed.ShouldBeFalse();
    }

    [Fact]
    public void NoMilestones_AnEmptyOpenWreath()
    {
        Wreath.Of([]).ShouldBe(new WreathState(0, 24, false, false));
    }
}

public class MilestoneEvaluatorTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid MaterialId = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly Mock<IMaterialHistoryRepository> _history = new();
    private readonly Mock<IMilestoneRepository> _milestones = new();
    private readonly List<MaterialMilestone> _added = [];

    private MilestoneEvaluator Sut(params IMilestoneRule[] rules)
    {
        var zones = new Mock<IUserTimeZoneProvider>();
        zones.Setup(x => x.GetAsync(UserId)).ReturnsAsync(TimeZoneInfo.Utc);
        var time = new Mock<TimeProvider>();
        time.Setup(x => x.GetUtcNow()).Returns(new DateTimeOffset(Now));
        _history.Setup(x => x.GetMasteryItemsAsync(MaterialId)).ReturnsAsync([]);
        _history.Setup(x => x.GetItemReviewsAsync(MaterialId)).ReturnsAsync([]);
        _milestones.Setup(x => x.TryAddAsync(It.IsAny<MaterialMilestone>()))
            .Callback<MaterialMilestone>(_added.Add)
            .ReturnsAsync(true);

        return new MilestoneEvaluator(rules, _history.Object, _milestones.Object, zones.Object, time.Object);
    }

    private void Events(params DateTime[] times) =>
        _history.Setup(x => x.GetMaterialActivityAsync(UserId, MaterialId)).ReturnsAsync(times.Select(t => new MaterialActivityEvent
        {
            Id = Guid.NewGuid(), UserId = UserId, MaterialId = MaterialId, Type = MaterialActivityType.FlashcardReviewed,
            OccurredAt = t, DedupeKey = Guid.NewGuid().ToString(), CreatedAt = t,
        }).ToList());

    [Fact]
    public async Task AwardsWhatIsNew_SkipsWhatWasAwarded()
    {
        Events(Now.AddDays(-3), Now.AddDays(-2), Now.AddDays(-1));
        _milestones.Setup(x => x.GetAsync(UserId, MaterialId)).ReturnsAsync(
        [
            new MaterialMilestone { Type = MilestoneType.FirstSession, Threshold = 1, AchievedAt = Now, CreatedAt = Now },
        ]);
        _milestones.Setup(x => x.GetLiveSinceAsync(UserId)).ReturnsAsync(Now.AddDays(-10));

        var awarded = await Sut(new FirstSessionRule(), new StreakRule()).EvaluateAsync(UserId, MaterialId);

        var streak = awarded.ShouldHaveSingleItem();
        streak.Type.ShouldBe(MilestoneType.Streak);
        streak.Threshold.ShouldBe(3);
        streak.IsBackfilled.ShouldBeFalse();
        _added.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ReachedBeforeTheLogWasLive_IsBackfilled()
    {
        Events(Now.AddDays(-30));
        _milestones.Setup(x => x.GetAsync(UserId, MaterialId)).ReturnsAsync([]);
        _milestones.Setup(x => x.GetLiveSinceAsync(UserId)).ReturnsAsync(Now.AddDays(-1));

        var awarded = await Sut(new FirstSessionRule()).EvaluateAsync(UserId, MaterialId);

        awarded.ShouldHaveSingleItem().IsBackfilled.ShouldBeTrue();
    }

    [Fact]
    public async Task LostRace_IsNotReportedAsNew()
    {
        Events(Now.AddDays(-1));
        _milestones.Setup(x => x.GetAsync(UserId, MaterialId)).ReturnsAsync([]);
        var sut = Sut(new FirstSessionRule());
        // Another evaluation inserted it a moment earlier
        _milestones.Setup(x => x.TryAddAsync(It.IsAny<MaterialMilestone>())).ReturnsAsync(false);

        (await sut.EvaluateAsync(UserId, MaterialId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task NoEvents_NothingToEvaluate()
    {
        _history.Setup(x => x.GetMaterialActivityAsync(UserId, MaterialId)).ReturnsAsync([]);

        (await Sut(new FirstSessionRule()).EvaluateAsync(UserId, MaterialId)).ShouldBeEmpty();
        _milestones.Verify(x => x.TryAddAsync(It.IsAny<MaterialMilestone>()), Times.Never);
    }
}

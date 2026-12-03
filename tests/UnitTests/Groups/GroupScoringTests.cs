using Application.Groups;
using Application.MaterialHistory;
using Application.Statistics;
using Domain.Utility.Activity;
using Domain.Utility.Group;
using Shouldly;

namespace UnitTests.Groups;

public class GroupScoringTests
{
    private static readonly Guid Material = Guid.NewGuid();
    private static readonly TimeZoneInfo Kyiv = UserTimeZone.Resolve("Europe/Kyiv");
    private static readonly TimeZoneInfo Oslo = UserTimeZone.Resolve("Europe/Oslo");

    private static ActivityPoint Answer(DateTime at, Guid item, bool correct, MaterialActivityType type = MaterialActivityType.QuestionAnswered) =>
        new(Material, type, at, null, correct, item);

    private static DateTime Utc(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, DateTimeKind.Utc);

    [Fact]
    public void OnlyTheFirstTryAtAnItem_Counts_SoRepeatingEarnsNothing()
    {
        var item = Guid.NewGuid();
        var events = new[]
        {
            Answer(Utc(2, 8), item, false),
            // Right on the second try that day: no point
            Answer(Utc(2, 9), item, true),
            Answer(Utc(2, 10), Guid.NewGuid(), true),
            Answer(Utc(2, 11), Guid.NewGuid(), true, MaterialActivityType.FlashcardReviewed),
        };

        var day = GroupScoring.Days(events, Kyiv).Single().Value;

        day.FirstAttempts.ShouldBe(3);
        day.FirstCorrect.ShouldBe(2);
        day.Points.ShouldBe(GroupScoring.DayPoints + 2);
    }

    [Fact]
    public void ATakenBackAnswer_KeepsTheDay_ButEarnsNoPoint()
    {
        var overridden = new ActivityPoint(Material, MaterialActivityType.FlashcardReviewed, Utc(2, 8), null, true, Guid.NewGuid(),
            Overridden: true);

        var day = GroupScoring.Days([overridden, Answer(Utc(2, 9), Guid.NewGuid(), true)], Kyiv).Single().Value;

        day.FirstAttempts.ShouldBe(2);
        day.FirstCorrect.ShouldBe(1);
        day.Points.ShouldBe(GroupScoring.DayPoints + 1);
    }

    [Fact]
    public void AnswerPoints_HaveACeilingADay()
    {
        var events = Enumerable.Range(0, 60).Select(i => Answer(Utc(2, 8).AddMinutes(i), Guid.NewGuid(), true));

        GroupScoring.Days(events, Kyiv).Single().Value.Points.ShouldBe(GroupScoring.DayPoints + GroupScoring.MaxAnswerPoints);
    }

    [Fact]
    public void AnEssay_MakesADay_AddingWordsDoesNot()
    {
        var essay = new ActivityPoint(Material, MaterialActivityType.EssayChecked, Utc(2, 8), null, null, Guid.NewGuid());
        var word = new ActivityPoint(Material, MaterialActivityType.WordAdded, Utc(3, 8), null, null, Guid.NewGuid());

        var days = GroupScoring.Days([essay, word], Kyiv);

        days.Keys.ShouldBe([new DateOnly(2026, 12, 2)]);
        days.Single().Value.Points.ShouldBe(GroupScoring.DayPoints);
    }

    [Fact]
    public void Days_AreTheGroupsLocalDays()
    {
        // 23:30 UTC on the 2nd is already the 3rd in Kyiv (UTC+2 in winter)
        GroupScoring.Days([Answer(Utc(2, 23, 30), Guid.NewGuid(), true)], Kyiv).Keys.Single().ShouldBe(new DateOnly(2026, 12, 3));
        GroupScoring.Days([Answer(Utc(2, 23, 30), Guid.NewGuid(), true)], TimeZoneInfo.Utc).Keys.Single().ShouldBe(new DateOnly(2026, 12, 2));
    }

    [Theory]
    [InlineData("2026-12-07", "2026-12-07")]
    [InlineData("2026-12-09", "2026-12-07")]
    [InlineData("2026-12-13", "2026-12-07")]
    public void TheWeek_StartsOnMonday(string day, string monday)
    {
        GroupScoring.WeekStart(DateOnly.Parse(day)).ShouldBe(DateOnly.Parse(monday));
    }

    [Fact]
    public void AMember_CountsFromTheDayAfterJoining_AndNotOnTheDayTheyLeft()
    {
        var day = new DateOnly(2026, 12, 2);
        var before = new MemberSpan(Guid.NewGuid(), Utc(1, 12), null);
        var joinedThatDay = new MemberSpan(Guid.NewGuid(), Utc(2, 8), null);
        var leftThatDay = new MemberSpan(Guid.NewGuid(), Utc(1, 12), Utc(2, 15));
        var leftAfter = new MemberSpan(Guid.NewGuid(), Utc(1, 12), Utc(3, 15));

        GroupScoring.CountsOn(before, day, Kyiv).ShouldBeTrue();
        GroupScoring.CountsOn(joinedThatDay, day, Kyiv).ShouldBeFalse();
        GroupScoring.CountsOn(leftThatDay, day, Kyiv).ShouldBeFalse();
        GroupScoring.CountsOn(leftAfter, day, Kyiv).ShouldBeTrue();
    }

    [Fact]
    public void ADayOfTheClockChange_HasItsOwnLength()
    {
        // Oslo moves to summer time on 29 March 2026: that local day is 23 hours long
        var day = new DateOnly(2026, 3, 29);
        var start = UserTimeZone.StartOfLocalDayUtc(day, Oslo);
        var end = UserTimeZone.EndOfLocalDayUtc(day, Oslo);
        (end - start).ShouldBe(TimeSpan.FromHours(23));

        // Joined a minute before the day began: counts; a minute after: from tomorrow
        GroupScoring.CountsOn(new MemberSpan(Guid.NewGuid(), start.AddMinutes(-1), null), day, Oslo).ShouldBeTrue();
        GroupScoring.CountsOn(new MemberSpan(Guid.NewGuid(), start.AddMinutes(1), null), day, Oslo).ShouldBeFalse();
    }

    private static Dictionary<DateOnly, DayOutcome> Closed(params DayOutcome[] days) => days.ToDictionary(x => x.Date);

    private static DateOnly D(int day) => new(2026, 12, day);

    [Fact]
    public void GroupStreak_GoesOnOnlyWhileEveryoneStudied()
    {
        var closed = Closed(
            new DayOutcome(D(1), StreakMode.Collective, 3, 2),
            new DayOutcome(D(2), StreakMode.Collective, 3, 3),
            new DayOutcome(D(3), StreakMode.Collective, 3, 3));

        // Today not finished yet: nothing lost
        GroupScoring.CollectiveStreak(closed, new DayOutcome(D(4), StreakMode.Collective, 3, 1), D(1)).ShouldBe(2);
        // Everyone already studied today
        GroupScoring.CollectiveStreak(closed, new DayOutcome(D(4), StreakMode.Collective, 3, 3), D(1)).ShouldBe(3);
    }

    [Fact]
    public void GroupStreak_PassesOverDaysNobodyWasExpected_AndStopsAtTheOtherMode()
    {
        var closed = Closed(
            new DayOutcome(D(1), StreakMode.Collective, 2, 2),
            new DayOutcome(D(2), StreakMode.Individual, 2, 2),
            new DayOutcome(D(3), StreakMode.Collective, 2, 2),
            new DayOutcome(D(4), StreakMode.Collective, 0, 0),
            new DayOutcome(D(5), StreakMode.Collective, 2, 2));

        GroupScoring.CollectiveStreak(closed, new DayOutcome(D(6), StreakMode.Collective, 2, 0), D(1)).ShouldBe(2);
    }

    [Fact]
    public void GroupStreak_StopsAtAMissingDay_AndAtTheGroupsFirstDay()
    {
        GroupScoring.CollectiveStreak(Closed(new DayOutcome(D(1), StreakMode.Collective, 1, 1)),
            new DayOutcome(D(3), StreakMode.Collective, 1, 0), D(1)).ShouldBe(0);

        GroupScoring.CollectiveStreak(Closed(new DayOutcome(D(1), StreakMode.Collective, 1, 1)),
            new DayOutcome(D(2), StreakMode.Collective, 1, 0), D(2)).ShouldBe(0);
    }

    [Fact]
    public void AGroupOfOne_IsThatPersonsStreak()
    {
        var closed = Closed(new DayOutcome(D(1), StreakMode.Collective, 1, 1), new DayOutcome(D(2), StreakMode.Collective, 1, 1));

        GroupScoring.CollectiveStreak(closed, new DayOutcome(D(3), StreakMode.Collective, 1, 1), D(1)).ShouldBe(3);
    }

    [Fact]
    public void AChosenMode_StartsOnItsDay()
    {
        GroupScoring.ModeOn(D(3), StreakMode.Individual, StreakMode.Collective, D(4)).ShouldBe(StreakMode.Individual);
        GroupScoring.ModeOn(D(4), StreakMode.Individual, StreakMode.Collective, D(4)).ShouldBe(StreakMode.Collective);
        GroupScoring.ModeOn(D(4), StreakMode.Individual, null, null).ShouldBe(StreakMode.Individual);
    }

    [Fact]
    public void Outcome_KeepsTheDayWhenEveryoneExpectedStudied()
    {
        var a = new MemberSpan(Guid.NewGuid(), Utc(1, 1), null);
        var b = new MemberSpan(Guid.NewGuid(), Utc(1, 1), null);
        var late = new MemberSpan(Guid.NewGuid(), Utc(2, 12), null);

        var outcome = GroupScoring.Outcome(D(2), StreakMode.Collective, [a, b, late], id => id != late.MemberId, Kyiv);

        outcome.Expected.ShouldBe(2);
        outcome.Kept.ShouldBeTrue();
        new DayOutcome(D(2), StreakMode.Collective, 0, 0).Kept.ShouldBeFalse();
    }
}

using Application.MaterialHistory;
using Domain.Utility.Activity;
using Shouldly;

namespace UnitTests.MaterialHistory;

public class StudySessionsTests
{
    private static readonly DateTime T0 = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private static ActivityPoint Card(Guid material, double minutes, DateTime? startedAt = null) =>
        new(material, MaterialActivityType.FlashcardReviewed, T0.AddMinutes(minutes), startedAt, true);

    [Fact]
    public void Earned_IsThePauseBeforeEachEvent()
    {
        var earned = StudySessions.Earned([Card(A, 0), Card(A, 1), Card(A, 3)]);

        earned.ShouldBe([TimeSpan.Zero, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)]);
    }

    [Fact]
    public void Earned_AnIdlePauseCountsFiveMinutesAtMost()
    {
        // A tab left open for 25 minutes is still the same sitting, but only 5 minutes of study
        var earned = StudySessions.Earned([Card(A, 0), Card(A, 25)]);

        earned[1].ShouldBe(StudySessions.IdleCap);
    }

    [Fact]
    public void Earned_AfterABreak_CountsFromTheStartOfTheAttemptOrSession()
    {
        var earned = StudySessions.Earned(
        [
            Card(A, 0),
            // Over 30 minutes later, in a session started two minutes before the answer
            Card(A, 60, startedAt: T0.AddMinutes(58)),
            // A word typed in after another long break has nothing to count from
            new ActivityPoint(A, MaterialActivityType.WordAdded, T0.AddMinutes(120), null, null),
        ]);

        earned.ShouldBe([TimeSpan.Zero, TimeSpan.FromMinutes(2), TimeSpan.Zero]);
    }

    [Fact]
    public void Earned_ASessionStartedLongBefore_CountsNoMoreThanTheCap()
    {
        var earned = StudySessions.Earned([Card(A, 0, startedAt: T0.AddMinutes(-20))]);

        earned[0].ShouldBe(StudySessions.IdleCap);
    }

    [Fact]
    public void Earned_MaterialsTakingTurns_NeverCountTheSameMinuteTwice()
    {
        // "Today" mixes words of two materials: A, B, A, B one minute apart
        var stream = new[] { Card(A, 0), Card(B, 1), Card(A, 2), Card(B, 3) };

        var earned = StudySessions.Earned(stream);

        var a = stream.Select((x, i) => (x, earned[i])).Where(x => x.x.MaterialId == A).Sum(x => x.Item2.TotalMinutes);
        var b = stream.Select((x, i) => (x, earned[i])).Where(x => x.x.MaterialId == B).Sum(x => x.Item2.TotalMinutes);
        // Three minutes of study in all, shared between the two, not three for each
        (a + b).ShouldBe(3);
        a.ShouldBe(1);
        b.ShouldBe(2);
    }

    [Fact]
    public void Sessions_SplitOnAPauseOverThirtyMinutes_PerMaterial()
    {
        var sessions = StudySessions.Sessions(
        [
            Card(A, 0), Card(A, 30), // exactly 30 minutes: still the same sitting
            Card(B, 40),
            Card(A, 61),             // 31 minutes after the last A: a new one
        ]);

        sessions.Where(x => x.MaterialId == A).Select(x => x.Events).ShouldBe([2, 1]);
        sessions.Count(x => x.MaterialId == B).ShouldBe(1);
    }

    [Fact]
    public void Earned_EqualTimes_EarnNothing()
    {
        StudySessions.Earned([Card(A, 0), Card(A, 0)]).ShouldAllBe(x => x == TimeSpan.Zero);
    }
}

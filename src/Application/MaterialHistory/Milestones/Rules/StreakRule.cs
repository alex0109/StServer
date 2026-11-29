using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// Days in a row with study on the material, the longest run so far. A record: each step once,
// on the day a run first got that long
public sealed class StreakRule : IMilestoneRule
{
    public static readonly int[] Steps = [3, 7, 14, 30, 60, 100];

    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context)
    {
        var reached = new Dictionary<int, DateTime>();
        var run = 0;
        DateOnly? previous = null;

        foreach (var day in context.Days)
        {
            run = previous is { } last && day.Date == last.AddDays(1) ? run + 1 : 1;
            previous = day.Date;

            foreach (var step in Steps)
            {
                if (run >= step) reached.TryAdd(step, day.FirstAt);
            }
        }

        return reached.Select(x => new MilestoneAward(MilestoneType.Streak, x.Key, x.Value));
    }
}

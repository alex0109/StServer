using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// The first day the material ended at or above the share, reached with that day's last study
public sealed class MasteryRule : IMilestoneRule
{
    public static readonly int[] Steps = [25, 50, 75, 100];

    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context)
    {
        foreach (var step in Steps)
        {
            var day = context.Days.FirstOrDefault(x => x.MasteryPercent >= step);
            if (day is not null)
                yield return new MilestoneAward(MilestoneType.Mastery, step, day.LastAt);
        }
    }
}

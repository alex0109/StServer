using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// Days with study on the material, in the user's calendar, not necessarily in a row
public sealed class ActiveDaysRule : IMilestoneRule
{
    public static readonly int[] Steps = [7, 30, 100];

    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context) =>
        MilestoneSteps.ByCount(MilestoneType.ActiveDays, Steps, context.Days.Select(x => x.FirstAt).ToList());
}

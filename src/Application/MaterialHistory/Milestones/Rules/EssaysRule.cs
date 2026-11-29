using Domain.Utility.Activity;
using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// Different essays checked; checking the same essay again is not another one
public sealed class EssaysRule : IMilestoneRule
{
    public static readonly int[] Steps = [1, 5, 10, 25];

    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context) =>
        MilestoneSteps.ByCount(MilestoneType.Essays, Steps,
            context.Events
                .Where(x => x.Type == MaterialActivityType.EssayChecked)
                .GroupBy(x => x.ItemId)
                .Select(g => g.First().At)
                .Order()
                .ToList());
}

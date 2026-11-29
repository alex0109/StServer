using Domain.Utility.Activity;
using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// Words the user added, AI generated ones included; words copied with a material never got an event
public sealed class WordsAddedRule : IMilestoneRule
{
    public static readonly int[] Steps = [50, 100, 250, 500];

    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context) =>
        MilestoneSteps.ByCount(MilestoneType.WordsAdded, Steps,
            context.Events.Where(x => x.Type == MaterialActivityType.WordAdded).Select(x => x.At).ToList());
}

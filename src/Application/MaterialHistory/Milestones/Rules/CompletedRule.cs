using Domain.Utility.Activity;
using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// The first time the material was finished; reopening and finishing again is the same milestone
public sealed class CompletedRule : IMilestoneRule
{
    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context)
    {
        var finished = context.Events.FirstOrDefault(x => x.Type == MaterialActivityType.MaterialCompleted);

        if (finished is not null)
            yield return new MilestoneAward(MilestoneType.Completed, 1, finished.At);
    }
}

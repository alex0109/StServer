using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// Words that reached the "learned" bar of MaterialMastery
public sealed class WordsLearnedRule : IMilestoneRule
{
    public static readonly int[] Steps = [50, 100, 250, 500];

    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context) =>
        MilestoneSteps.ByCount(MilestoneType.WordsLearned, Steps, context.WordsLearnedAt);
}

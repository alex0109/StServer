using Domain.Utility.Activity;
using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// The first answer or review on the material; adding words or notes is not a sitting yet
public sealed class FirstSessionRule : IMilestoneRule
{
    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context)
    {
        var first = context.Events.FirstOrDefault(x => x.Type is MaterialActivityType.QuestionAnswered
            or MaterialActivityType.QuestionReviewed or MaterialActivityType.FlashcardReviewed);

        if (first is not null)
            yield return new MilestoneAward(MilestoneType.FirstSession, 1, first.At);
    }
}

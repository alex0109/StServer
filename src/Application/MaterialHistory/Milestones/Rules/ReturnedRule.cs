using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// Back on the material after at least 14 days without it. Every return counts: the threshold is the
// local day number of the return, which keeps each one unique
public sealed class ReturnedRule : IMilestoneRule
{
    public const int BreakDays = 14;

    public IEnumerable<MilestoneAward> Evaluate(MilestoneContext context)
    {
        for (var i = 1; i < context.Days.Count; i++)
        {
            var missed = context.Days[i].Date.DayNumber - context.Days[i - 1].Date.DayNumber - 1;
            if (missed >= BreakDays)
                yield return new MilestoneAward(MilestoneType.Returned, context.Days[i].Date.DayNumber, context.Days[i].FirstAt);
        }
    }
}

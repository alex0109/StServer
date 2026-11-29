using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones;

// One kind of milestone. A new kind is one more class: rules are found by DI, nothing lists them
public interface IMilestoneRule
{
    // Every step of this kind the material has reached, with the moment it was reached.
    // Pure and complete each time: the evaluator skips what was already awarded
    IEnumerable<MilestoneAward> Evaluate(MilestoneContext context);
}

public sealed record MilestoneAward(MilestoneType Type, int Threshold, DateTime AchievedAt);

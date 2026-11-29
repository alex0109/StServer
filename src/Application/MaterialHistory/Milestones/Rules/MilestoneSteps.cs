using Domain.Utility.Milestone;

namespace Application.MaterialHistory.Milestones.Rules;

// Steps reached by counting: the n-th time something happened reaches the step n
internal static class MilestoneSteps
{
    public static IEnumerable<MilestoneAward> ByCount(MilestoneType type, IReadOnlyList<int> steps, IReadOnlyList<DateTime> times) =>
        steps
            .Where(step => times.Count >= step)
            .Select(step => new MilestoneAward(type, step, times[step - 1]));
}

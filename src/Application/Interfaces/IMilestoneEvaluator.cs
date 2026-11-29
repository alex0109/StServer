using Domain.Entities;

namespace Application.Interfaces;

public interface IMilestoneEvaluator
{
    // Runs every rule on the material and awards what is new. The returned milestones are the
    // "milestone achieved" moment: the client offers a share card for those that are not backfilled
    Task<List<MaterialMilestone>> EvaluateAsync(Guid userId, Guid materialId);
}

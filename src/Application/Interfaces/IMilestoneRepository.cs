using Domain.Entities;

namespace Application.Interfaces;

public interface IMilestoneRepository
{
    Task<List<MaterialMilestone>> GetAsync(Guid userId, Guid materialId);

    // False when the milestone was already there: the unique key decides, also between two evaluations at once
    Task<bool> TryAddAsync(MaterialMilestone milestone);

    // When the user's activity started being recorded live; null if it never was (only rebuilt history)
    Task<DateTime?> GetLiveSinceAsync(Guid userId);
}

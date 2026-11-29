using Domain.Entities;
using Domain.Utility.Milestone;

namespace Application.MaterialHistory;

// HasGoldLeaf is kept for a future "exam passed" milestone and is always false for now
public sealed record WreathState(int Leaves, int MaxLeaves, bool IsClosed, bool HasGoldLeaf);

// The laurel wreath of a material: never stored, always drawn from its milestones.
// Every milestone adds a leaf, finishing the material closes the wreath
public static class Wreath
{
    // Twelve leaves on each branch
    public const int MaxLeaves = 24;

    public static WreathState Of(IEnumerable<MaterialMilestone> milestones)
    {
        var list = milestones.ToList();
        var leaves = list.Count(x => x.Type != MilestoneType.Completed);

        return new WreathState(
            Leaves: Math.Min(leaves, MaxLeaves),
            MaxLeaves: MaxLeaves,
            IsClosed: list.Any(x => x.Type == MilestoneType.Completed),
            HasGoldLeaf: false);
    }
}

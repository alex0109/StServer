using Domain.Utility.Milestone;

namespace Domain.Entities;

// A step reached on a material. Awarded once: the key (user, material, type, threshold) is unique,
// so two evaluations at the same time can't award it twice
public class MaterialMilestone
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid MaterialId { get; set; }
    public Material Material { get; set; } = null!;
    public MilestoneType Type { get; set; }
    public int Threshold { get; set; }
    // When it was reached, which may be long before it was awarded
    public required DateTime AchievedAt { get; set; }
    // Reached before the activity log was recorded live: shown in the history, never offered for sharing
    public bool IsBackfilled { get; set; }
    public required DateTime CreatedAt { get; set; }
}

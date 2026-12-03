namespace Domain.Entities;

// One person in a group. The row stays after leaving, so a removed member stays out of this group
public class GroupMember
{
    // Shown to other members instead of the user's id
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }
    public StudyGroup Group { get; set; } = null!;

    public Guid UserId { get; set; }

    // The material the member studies: their copy, or the owner's own material. Null once it was deleted
    public Guid? MaterialId { get; set; }

    public required DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }
    // Removed by the owner: can't come back by the link until the owner lets them
    public DateTime? RemovedAt { get; set; }

    public bool IsActive => LeftAt is null && RemovedAt is null;
}

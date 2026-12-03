using Domain.Utility.Group;

namespace Domain.Entities;

// A fixed phrase one member of a group sent another who hadn't studied yet. One per pair a day: the
// unique (FromUserId, ToUserId, LocalDate) makes a second one impossible, even from two requests at once
public class GroupNudge
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }
    public StudyGroup Group { get; set; } = null!;

    public Guid FromUserId { get; set; }
    public Guid ToUserId { get; set; }

    // The group's day it was sent on
    public DateOnly LocalDate { get; set; }
    public NudgePhrase Phrase { get; set; }

    public required DateTime CreatedAt { get; set; }
}

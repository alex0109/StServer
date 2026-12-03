using Domain.Utility.Group;

namespace Domain.Entities;

// One finished day of a group, in the group's time zone: who had to study, who did, and whether the group's
// streak went on. Written once when the day is over; a run that comes again finds it there and leaves it
public class GroupDay
{
    public Guid GroupId { get; set; }
    public StudyGroup Group { get; set; } = null!;

    public DateOnly LocalDate { get; set; }

    // The mode that day: only collective days make the group's streak
    public StreakMode Mode { get; set; }

    // Members at the start of the day who were still in at its end
    public int Expected { get; set; }
    public int Active { get; set; }
    // Everyone expected studied; a day nobody was expected on is neither kept nor broken
    public bool Kept { get; set; }

    public required DateTime ComputedAt { get; set; }
}

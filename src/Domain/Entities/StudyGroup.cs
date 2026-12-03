using System.ComponentModel.DataAnnotations;
using Domain.Utility.Group;
using Domain.Utility.Material;

namespace Domain.Entities;

// People who study one material together, joined only by link. The material is the source their copies follow:
// a library material, or the owner's own material. No chat: members see names, streaks and stats only
public class StudyGroup
{
    public const int NameMaxLength = 40;

    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }

    [MaxLength(NameMaxLength)]
    public required string Name { get; set; }

    public SyncSourceType SourceType { get; set; }
    public Guid SourceId { get; set; }

    public StreakMode StreakMode { get; set; }
    // A change of mode starts on the next day of the group, so nobody loses a day to it
    public StreakMode? NextStreakMode { get; set; }
    public DateOnly? NextStreakModeFrom { get; set; }

    // IANA name, the owner's at creation: one day boundary for the whole group
    [MaxLength(64)]
    public required string TimeZone { get; set; }

    // Random, URL-safe; kept as is so the link can be copied any time. A new one replaces it at once
    [MaxLength(32)]
    public required string InviteToken { get; set; }

    public int MaxMembers { get; set; }

    public required DateTime CreatedAt { get; set; }
    // Deleted by the owner, left by everyone, or its source is gone: kept for the record, shown nowhere
    public DateTime? ArchivedAt { get; set; }

    public List<GroupMember> Members { get; set; } = [];
}

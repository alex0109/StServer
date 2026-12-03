using Domain.Utility.Group;

namespace Application.DTOs.Group;

public class GroupCreateDto
{
    // One of the user's materials: their own, or a library copy
    public Guid MaterialId { get; set; }
    // The material's title when left out
    public string? Name { get; set; }
    public StreakMode StreakMode { get; set; }
    // For a user without one yet: members are shown by it. Ignored when the profile has a nickname
    public string? Nickname { get; set; }
}

// Only the sent fields change
public class GroupUpdateDto
{
    public string? Name { get; set; }
    public StreakMode? StreakMode { get; set; }
}

public class GroupMemberDto
{
    // Not the user's id
    public Guid Id { get; init; }
    public string? Nickname { get; init; }
    public bool IsOwner { get; init; }
    public bool IsYou { get; init; }
    public DateTime JoinedAt { get; init; }

    // Place in this week's ranking, from 1
    public int Rank { get; init; }
    // In the member's own day, like their streak
    public bool StudiedToday { get; init; }
    public int Streak { get; init; }
    public int WeekDays { get; init; }
    public int WeekPoints { get; init; }
    // How much of the material the member knows, 0 to 100; null before they studied it
    public double? Progress { get; init; }
    // Right on the first try this week, 0 to 100: only in the member's own row, never shown to others
    public double? Accuracy { get; init; }
    // The caller may send this member a nudge now: they haven't studied today, allow nudges, and got none from the caller today
    public bool CanNudge { get; init; }
}

public class GroupNudgeDto
{
    public NudgePhrase Phrase { get; set; }
}

public class GroupCollectiveDto
{
    public int Streak { get; init; }
    // Members expected today (in since the day began) and how many of them studied already
    public int ExpectedToday { get; init; }
    public int ActiveToday { get; init; }
}

public class GroupRemovedMemberDto
{
    public Guid Id { get; init; }
    public string? Nickname { get; init; }
    public DateTime RemovedAt { get; init; }
}

public class GroupDto
{
    public Guid Id { get; init; }
    public required string Name { get; init; }
    public required string MaterialTitle { get; init; }
    public bool IsFromLibrary { get; init; }
    // What the caller studies in this group: their copy, or for the owner of an own material the original
    public Guid? MyMaterialId { get; init; }
    public bool IsOwner { get; init; }
    public StreakMode StreakMode { get; init; }
    // A change of mode waiting for the group's next day
    public StreakMode? NextStreakMode { get; init; }
    public DateOnly? NextStreakModeFrom { get; init; }
    public required string TimeZone { get; init; }
    public int MaxMembers { get; init; }
    // The app builds the link from it; any member may share it
    public required string InviteToken { get; init; }
    public DateTime CreatedAt { get; init; }
    // The group's day and the Monday its week began, in the group's time zone
    public DateOnly Today { get; init; }
    public DateOnly WeekStart { get; init; }
    // The group's streak, in collective mode only
    public GroupCollectiveDto? Collective { get; init; }
    // Ranked by this week's points
    public List<GroupMemberDto> Members { get; init; } = [];
    // The owner's list of removed members, who can be let back; empty for everyone else
    public List<GroupRemovedMemberDto> Removed { get; init; } = [];
}

public class GroupSummaryDto
{
    public Guid Id { get; init; }
    public required string Name { get; init; }
    public required string MaterialTitle { get; init; }
    public Guid? MyMaterialId { get; init; }
    public bool IsFromLibrary { get; init; }
    public int MemberCount { get; init; }
    public bool IsOwner { get; init; }
    public StreakMode StreakMode { get; init; }
    public bool StudiedToday { get; init; }
    public int MyStreak { get; init; }
    public int MyRank { get; init; }
    public GroupCollectiveDto? Collective { get; init; }
}

// What the invite page shows before joining, also to guests: nothing about the members but their number
public class GroupInviteDto
{
    public required string GroupName { get; init; }
    public required string MaterialTitle { get; init; }
    public int MemberCount { get; init; }
    public bool IsFull { get; init; }
}

// The invite token travels in the body, so it never lands in access logs
public class GroupInviteTokenDto
{
    public string Token { get; set; } = "";
    // Joining: for a user without a nickname yet
    public string? Nickname { get; set; }
}

namespace Application.Groups;

public class GroupsOptions
{
    public const string SectionName = "Groups";

    public int MaxMembers { get; set; } = 20;

    // One person who skips a day breaks a collective streak for everyone: the mode is for small groups
    public int CollectiveMaxMembers { get; set; } = 10;

    // Active groups one person can own; enough for every material they study with someone
    public int MaxOwnedGroups { get; set; } = 20;

    // Nudges one person can send a day, across all their groups
    public int MaxNudgesPerDay { get; set; } = 10;
}

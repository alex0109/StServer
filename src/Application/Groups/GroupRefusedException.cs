namespace Application.Groups;

public enum GroupRefusal
{
    // Removed by the owner: the link doesn't let them back
    Removed,
    Full,
    // Members are shown by nickname: one is needed before joining or creating
    NicknameRequired,
    // The collective mode is for small groups
    TooBigForCollective,
    TooManyGroups,
    // A locked copy follows someone else's material: a group needs the original
    NotOwnMaterial,
    // Nudges: one per pair a day, only to someone who hasn't studied yet and allows them, a few a day
    AlreadyNudged,
    AlreadyStudied,
    NudgesOff,
    TooManyNudges,
}

// Why a group action can't happen, with a code the app shows its own words for
public class GroupRefusedException : Exception
{
    public GroupRefusedException(GroupRefusal refusal, string message) : base(message)
    {
        Refusal = refusal;
    }

    public GroupRefusal Refusal { get; }

    public string Code => Refusal switch
    {
        GroupRefusal.Removed => "removed",
        GroupRefusal.Full => "full",
        GroupRefusal.NicknameRequired => "nickname_required",
        GroupRefusal.TooBigForCollective => "too_big_for_collective",
        GroupRefusal.TooManyGroups => "too_many_groups",
        GroupRefusal.AlreadyNudged => "already_nudged",
        GroupRefusal.AlreadyStudied => "already_studied",
        GroupRefusal.NudgesOff => "nudges_off",
        GroupRefusal.TooManyNudges => "too_many_nudges",
        _ => "not_own_material",
    };
}

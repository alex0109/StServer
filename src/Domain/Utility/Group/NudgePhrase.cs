namespace Domain.Utility.Group;

// The only things one member can send another: fixed, friendly phrases, never free text
public enum NudgePhrase
{
    NotYet = 0,
    GroupWaits = 1,
    FiveMinutes = 2,
}

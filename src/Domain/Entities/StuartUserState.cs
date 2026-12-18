namespace Domain.Entities;

// Stuart's limits of one account. Only times, never what was written
public class StuartUserState
{
    public Guid UserId { get; set; }

    // No new conversation before this, after one was closed for abuse
    public DateTime? CooldownUntil { get; set; }

    // The chat is off for the account until this, after too many closed conversations in a day.
    // The rest of Studytracker keeps working
    public DateTime? BlockedUntil { get; set; }

    // Waiting for an admin to look; cleared when an admin lifts the block
    public DateTime? FlaggedAt { get; set; }

    // Stuart's own invitations to study: the user can switch them off, and two "not now" in a row pause them
    public bool InitiativesOff { get; set; }
    public DateTime? LastInitiativeAt { get; set; }
    public int InitiativeDismissals { get; set; }
    public DateTime? InitiativesPausedUntil { get; set; }

    public DateTime UpdatedAt { get; set; }
}

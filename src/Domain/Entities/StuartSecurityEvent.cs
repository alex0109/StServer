using Domain.Utility.Stuart;

namespace Domain.Entities;

// A security signal from Stuart's chat. It never holds what was written: the chat itself is not stored.
// Deleted after 90 days
public class StuartSecurityEvent
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTime CreatedAt { get; set; }

    // Short code from a fixed list, e.g. prompt_extraction, canary, foreign_id
    public required string Category { get; set; }
    public StuartSeverity Severity { get; set; }
    public StuartSignalSource Source { get; set; }
    public Guid? ConversationId { get; set; }

    // Strikes it added to the conversation, and whether the conversation was closed because of it
    public int Strikes { get; set; }
    public bool ClosedConversation { get; set; }
}

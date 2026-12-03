using System.ComponentModel.DataAnnotations;

namespace Domain.Entities;

// A one-time link from the app to the bot ("t.me/<bot>?start=<token>"). Only the token's SHA-256 is kept;
// it works once and for a few minutes
public class TelegramLinkToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    [MaxLength(64)]
    public required string TokenHash { get; set; }

    public required DateTime CreatedAt { get; set; }
    public required DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }

    // The chat that opened the link is already another account's: it waits for the "move here" button
    public long? PendingChatId { get; set; }
}

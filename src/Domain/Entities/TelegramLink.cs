namespace Domain.Entities;

// The Telegram chat a user's reminders go to. One chat per user and one user per chat. Bound only through a
// one-time link the user made in the app, never by an id Telegram or the client sends
public class TelegramLink
{
    public Guid UserId { get; set; }

    // Private chat with the bot; for a private chat it is the Telegram user's id
    public long ChatId { get; set; }

    public required DateTime LinkedAt { get; set; }

    // The user blocked the bot (Telegram answered 403): nothing is sent until they open it again
    public DateTime? BlockedAt { get; set; }
}

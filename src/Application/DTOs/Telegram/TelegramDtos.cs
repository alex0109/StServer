namespace Application.DTOs.Telegram;

public class TelegramStatusDto
{
    // The bot is set up on the server; without it the app hides Telegram
    public bool Available { get; init; }
    public bool Connected { get; init; }
    // Connected, but the user blocked the bot: nothing arrives until they open it again
    public bool Blocked { get; init; }
    public DateTime? LinkedAt { get; init; }
}

// Opens the bot with a one-time token; works once, for a few minutes
public class TelegramLinkDto
{
    public required string Url { get; init; }
    public required DateTime ExpiresAt { get; init; }
}

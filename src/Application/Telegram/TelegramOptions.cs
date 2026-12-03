namespace Application.Telegram;

// The bot's token and the webhook secret come from environment variables only (TELEGRAM_BOT_TOKEN,
// TELEGRAM_WEBHOOK_SECRET); this section holds what may be seen
public class TelegramOptions
{
    public const string SectionName = "Telegram";

    // Without "@", for the t.me links. Empty keeps the feature hidden in the app
    public string BotUsername { get; set; } = "";

    // Local development has no public address for a webhook: the server asks Telegram for updates itself
    public bool UsePolling { get; set; }

    // Telegram allows about 30 messages a second to different chats and 1 a second to one chat
    public int MessagesPerSecond { get; set; } = 25;

    public int LinkMinutes { get; set; } = 10;

    // Network and server errors; a blocked bot or a refused message is never retried
    public int MaxAttempts { get; set; } = 5;

    // A reminder that waited longer is not worth sending any more
    public int MaxDelayHours { get; set; } = 12;

    public int UpdatesKeepDays { get; set; } = 7;
}

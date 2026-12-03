using System.Text.RegularExpressions;

namespace Infrastructure.Telegram;

// Secrets of the bot, from environment variables only; never in appsettings, never logged
public sealed partial record TelegramSettings(string? BotToken, string? WebhookSecret)
{
    public const string BotTokenVariable = "TELEGRAM_BOT_TOKEN";
    public const string WebhookSecretVariable = "TELEGRAM_WEBHOOK_SECRET";

    public bool IsComplete => BotToken is not null && WebhookSecret is not null;

    public static TelegramSettings FromEnvironment()
    {
        var token = Environment.GetEnvironmentVariable(BotTokenVariable)?.Trim();
        var secret = Environment.GetEnvironmentVariable(WebhookSecretVariable)?.Trim();

        return new TelegramSettings(
            token is not null && TokenPattern().IsMatch(token) ? token : null,
            // What Telegram accepts as secret_token: 1-256 of A-Z a-z 0-9 _ -; shorter than 32 is too easy to guess
            secret is not null && SecretPattern().IsMatch(secret) ? secret : null);
    }

    [GeneratedRegex(@"^\d{5,}:[A-Za-z0-9_-]{30,}$")]
    private static partial Regex TokenPattern();

    [GeneratedRegex("^[A-Za-z0-9_-]{32,256}$")]
    private static partial Regex SecretPattern();
}

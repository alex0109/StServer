using System.Text.Json;
using Application.Telegram;

namespace Application.Interfaces;

// The Bot API, behind an interface: tests never reach the real Telegram
public interface ITelegramClient
{
    // A token and a webhook secret are set; without them nothing is sent and the webhook answers 404
    bool IsConfigured { get; }

    // Compared in constant time with the secret Telegram sends in X-Telegram-Bot-Api-Secret-Token
    bool VerifyWebhookSecret(string? secret);

    Task<TelegramSendResult> SendMessageAsync(long chatId, TelegramMessage message, CancellationToken ct = default);

    Task AnswerCallbackAsync(string callbackId, string? text = null, CancellationToken ct = default);

    // Points the bot's webhook at this address with the webhook secret; true when Telegram took it
    Task<bool> SetWebhookAsync(string url, CancellationToken ct = default);

    // Local development only, in place of a webhook
    Task<IReadOnlyList<JsonElement>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken ct = default);
}

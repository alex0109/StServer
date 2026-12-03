using System.Text.Json;
using Application.DTOs.Telegram;
using Application.Telegram;

namespace Application.Interfaces;

// The user's side in the app: connect, see the state, disconnect
public interface ITelegramLinkService
{
    Task<TelegramStatusDto> GetAsync();
    Task<TelegramLinkDto> CreateLinkAsync();
    Task UnlinkAsync();
}

public enum TelegramWebhookOutcome
{
    // No bot on this server
    NotConfigured,
    BadSecret,
    // Not JSON or no update id: answered, so Telegram doesn't keep sending it
    Ignored,
    Duplicate,
    Queued,
}

public interface ITelegramWebhookService
{
    Task<TelegramWebhookOutcome> ReceiveAsync(string? secret, byte[] body);
    // Updates the server fetched itself (local polling): no secret to check
    Task<TelegramWebhookOutcome> ReceiveTrustedAsync(JsonElement update);
}

// What the bot does with one update: commands, linking, the "move here" button
public interface ITelegramBotService
{
    Task HandleAsync(TelegramIncoming incoming);
    Task HandleJsonAsync(string update);
}

public interface ITelegramDeliveryService
{
    // Sends what is due; the number sent
    Task<int> DeliverAsync(CancellationToken ct = default);
    Task CleanupAsync();
}

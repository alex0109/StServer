using System.Text.Json;
using Application.Interfaces;
using Application.Telegram;
using Microsoft.Extensions.Logging;

namespace Application.Services;

// Answers Telegram at once: the update is stored by its id (a repeat does nothing) and handled in the background
public class TelegramWebhookService : ITelegramWebhookService
{
    private readonly ITelegramRepository _repo;
    private readonly ITelegramClient _client;
    private readonly ITelegramJobs _jobs;
    private readonly TimeProvider _time;
    private readonly ILogger<TelegramWebhookService> _logger;

    public TelegramWebhookService(
        ITelegramRepository repo, ITelegramClient client, ITelegramJobs jobs, TimeProvider time,
        ILogger<TelegramWebhookService> logger)
    {
        _repo = repo;
        _client = client;
        _jobs = jobs;
        _time = time;
        _logger = logger;
    }

    public async Task<TelegramWebhookOutcome> ReceiveAsync(string? secret, byte[] body)
    {
        if (!_client.IsConfigured) return TelegramWebhookOutcome.NotConfigured;

        if (!_client.VerifyWebhookSecret(secret))
        {
            _logger.LogWarning("Telegram webhook with a wrong secret");
            return TelegramWebhookOutcome.BadSecret;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return await ReceiveTrustedAsync(document.RootElement);
        }
        catch (JsonException)
        {
            return TelegramWebhookOutcome.Ignored;
        }
    }

    public async Task<TelegramWebhookOutcome> ReceiveTrustedAsync(JsonElement update)
    {
        if (TelegramUpdateParser.UpdateId(update) is not long updateId) return TelegramWebhookOutcome.Ignored;

        if (!await _repo.TryAddUpdateAsync(updateId, _time.GetUtcNow().UtcDateTime))
            return TelegramWebhookOutcome.Duplicate;

        await _jobs.ProcessUpdateAsync(update.GetRawText());
        return TelegramWebhookOutcome.Queued;
    }
}

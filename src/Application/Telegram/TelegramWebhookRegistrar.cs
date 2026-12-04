using Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Application.Telegram;

// Points the bot's webhook at this API on every start, so a webhook left on a wrong address (the website,
// an old host) fixes itself with the next deploy. Telegram takes the same address again without harm
public sealed class TelegramWebhookRegistrar
{
    // Waits between attempts: a start may come before the network is up
    public static readonly TimeSpan[] DefaultRetries = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    private readonly ITelegramClient _client;
    private readonly ILogger<TelegramWebhookRegistrar> _logger;
    private readonly IReadOnlyList<TimeSpan> _retries;

    public TelegramWebhookRegistrar(ITelegramClient client, ILogger<TelegramWebhookRegistrar> logger, IReadOnlyList<TimeSpan>? retries = null)
    {
        _client = client;
        _logger = logger;
        _retries = retries ?? DefaultRetries;
    }

    public async Task<bool> RegisterAsync(string? url, CancellationToken ct = default)
    {
        if (!_client.IsConfigured)
        {
            _logger.LogInformation("Telegram webhook not registered: no bot token or webhook secret");
            return false;
        }

        if (url is null)
        {
            _logger.LogWarning("Telegram webhook not registered: set {UrlVariable}, or run on Azure App Service ({HostVariable})",
                TelegramWebhookAddress.UrlVariable, TelegramWebhookAddress.HostVariable);
            return false;
        }

        for (var attempt = 0; ; attempt++)
        {
            if (await _client.SetWebhookAsync(url, ct))
            {
                _logger.LogInformation("Telegram webhook registered");
                return true;
            }

            if (attempt >= _retries.Count)
            {
                _logger.LogError("Telegram webhook not registered after {Attempts} attempts", attempt + 1);
                return false;
            }

            await Task.Delay(_retries[attempt], ct);
        }
    }
}

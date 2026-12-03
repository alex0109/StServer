using Application.Interfaces;
using Application.Telegram;

namespace Api.Common;

// Local development: no public address for a webhook, so the server asks Telegram for updates itself.
// Telegram refuses this while a webhook is set for the bot; remove the webhook first for a local bot
public sealed class TelegramPolling : BackgroundService
{
    private const int TimeoutSeconds = 25;

    private readonly IServiceScopeFactory _scopes;
    private readonly ITelegramClient _client;
    private readonly ILogger<TelegramPolling> _logger;

    public TelegramPolling(IServiceScopeFactory scopes, ITelegramClient client, ILogger<TelegramPolling> logger)
    {
        _scopes = scopes;
        _client = client;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_client.IsConfigured)
        {
            _logger.LogInformation("Telegram polling is off: no bot token or webhook secret");
            return;
        }

        long offset = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var updates = await _client.GetUpdatesAsync(offset, TimeoutSeconds, stoppingToken);
                if (updates.Count == 0)
                {
                    // An empty answer may also be an error (a webhook is set): don't spin
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                    continue;
                }

                using var scope = _scopes.CreateScope();
                var webhook = scope.ServiceProvider.GetRequiredService<ITelegramWebhookService>();
                foreach (var update in updates)
                {
                    if (TelegramUpdateParser.UpdateId(update) is long id) offset = Math.Max(offset, id + 1);
                    await webhook.ReceiveTrustedAsync(update);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Telegram polling failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}

using Application.Interfaces;
using Application.Telegram;

namespace Api.Common;

// Deployed servers only: registers the webhook in the background, so a slow Telegram never holds up the start
public sealed class TelegramWebhookRegistration : BackgroundService
{
    private readonly ITelegramClient _client;
    private readonly ILoggerFactory _loggers;

    public TelegramWebhookRegistration(ITelegramClient client, ILoggerFactory loggers)
    {
        _client = client;
        _loggers = loggers;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var registrar = new TelegramWebhookRegistrar(_client, _loggers.CreateLogger<TelegramWebhookRegistrar>());
        try
        {
            await registrar.RegisterAsync(TelegramWebhookAddress.FromEnvironment(), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The server stops before Telegram answered
        }
    }
}

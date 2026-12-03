using Application.Interfaces;

namespace Application.Jobs;

public class TelegramJob
{
    private readonly ITelegramBotService _bot;
    private readonly ITelegramDeliveryService _delivery;

    public TelegramJob(ITelegramBotService bot, ITelegramDeliveryService delivery)
    {
        _bot = bot;
        _delivery = delivery;
    }

    // One update the webhook stored
    public Task ProcessUpdate(string update) => _bot.HandleJsonAsync(update);

    // Every minute, and right after the reminder job made new ones
    public Task Deliver() => _delivery.DeliverAsync();

    public Task Cleanup() => _delivery.CleanupAsync();
}

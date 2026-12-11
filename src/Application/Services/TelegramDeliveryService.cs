using Application.Email;
using Application.Interfaces;
using Application.Telegram;
using Microsoft.Extensions.Logging;

namespace Application.Services;

// Sends the reminders queued for Telegram. Each row is claimed before it is sent, so two servers never send it
// twice; a row is marked sent right after Telegram took it. Paced under Telegram's limits: a few dozen messages
// a second overall, one a second per chat, and a pause when Telegram asks for one
public class TelegramDeliveryService : ITelegramDeliveryService
{
    private const int BatchSize = 200;
    // How long a sender holds a row; a crashed sender's rows come back after it
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PerChat = TimeSpan.FromSeconds(1);
    // A longer pause asked by Telegram ends this run; the next one picks up
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(30);

    private readonly ITelegramRepository _repo;
    private readonly ITelegramClient _client;
    private readonly TelegramOptions _options;
    private readonly EmailOptions _app;
    private readonly TimeProvider _time;
    private readonly ILogger<TelegramDeliveryService> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;
    private readonly IGroupNotifications? _groups;

    public TelegramDeliveryService(
        ITelegramRepository repo,
        ITelegramClient client,
        TelegramOptions options,
        EmailOptions app,
        TimeProvider time,
        ILogger<TelegramDeliveryService> logger,
        Func<TimeSpan, CancellationToken, Task>? wait = null,
        IGroupNotifications? groups = null)
    {
        _groups = groups;
        _repo = repo;
        _client = client;
        _options = options;
        _app = app;
        _time = time;
        _logger = logger;
        _wait = wait ?? ((delay, ct) => Task.Delay(delay, ct));
    }

    public async Task<int> DeliverAsync(CancellationToken ct = default)
    {
        if (!_client.IsConfigured) return 0;

        var gap = TimeSpan.FromSeconds(1.0 / Math.Max(1, _options.MessagesPerSecond));
        var lastToChat = new Dictionary<long, DateTime>();
        var sent = 0;

        foreach (var delivery in await _repo.GetDueDeliveriesAsync(Now, BatchSize))
        {
            ct.ThrowIfCancellationRequested();
            var now = Now;

            // Unlinked or blocked since it was queued, or too late to be of use
            if (delivery.ChatId is not long chatId || delivery.Blocked
                || now - delivery.CreatedAt > TimeSpan.FromHours(_options.MaxDelayHours))
            {
                await _repo.MarkFailedAsync(delivery.NotificationId, now);
                continue;
            }

            // A group left or ended since the reminder was made is not talked about
            var activeGroups = _groups is not null && TelegramTexts.IsAboutGroups(delivery.Type)
                ? await _groups.ActiveGroupIdsAsync(delivery.UserId)
                : null;
            var message = TelegramTexts.FromNotification(delivery.Language, _app.AppUrl, delivery.Type, delivery.Data, activeGroups,
                TelegramVoice.TurnOf(delivery.UserId, delivery.PeriodKey, delivery.CreatedAt));
            if (message is null)
            {
                await _repo.MarkFailedAsync(delivery.NotificationId, now);
                continue;
            }

            if (!await _repo.TryClaimAsync(delivery.NotificationId, now, now + Lease)) continue;

            if (lastToChat.TryGetValue(chatId, out var last) && Now - last < PerChat)
                await _wait(PerChat - (Now - last), ct);

            var result = await _client.SendMessageAsync(chatId, message, ct);
            lastToChat[chatId] = Now;

            switch (result.Status)
            {
                case TelegramSendStatus.Sent:
                    await _repo.MarkSentAsync(delivery.NotificationId, Now);
                    sent++;
                    break;
                case TelegramSendStatus.Blocked:
                    await _repo.MarkBlockedAsync(delivery.UserId, Now);
                    await _repo.MarkFailedAsync(delivery.NotificationId, Now);
                    break;
                case TelegramSendStatus.Rejected:
                    _logger.LogWarning("Telegram refused reminder {Type} for user {UserId}", delivery.Type, delivery.UserId);
                    await _repo.MarkFailedAsync(delivery.NotificationId, Now);
                    break;
                case TelegramSendStatus.RateLimited:
                {
                    // Not the row's fault: no attempt is counted
                    var pause = result.RetryAfter ?? TimeSpan.FromSeconds(5);
                    await _repo.RetryLaterAsync(delivery.NotificationId, delivery.Attempts, Now + pause);
                    if (pause > LongestPause) return sent;
                    await _wait(pause, ct);
                    break;
                }
                default:
                {
                    var attempts = delivery.Attempts + 1;
                    if (attempts >= _options.MaxAttempts)
                    {
                        await _repo.MarkFailedAsync(delivery.NotificationId, Now);
                    }
                    else
                    {
                        // 2, 4, 8, 16 minutes
                        await _repo.RetryLaterAsync(delivery.NotificationId, attempts, Now + TimeSpan.FromMinutes(Math.Pow(2, attempts)));
                    }
                    break;
                }
            }

            await _wait(gap, ct);
        }

        if (sent > 0) _logger.LogInformation("Telegram sender sent {Count} reminders", sent);
        return sent;
    }

    public async Task CleanupAsync()
    {
        var now = Now;
        await _repo.DeleteUpdatesBeforeAsync(now.AddDays(-_options.UpdatesKeepDays));
        await _repo.DeleteTokensExpiredBeforeAsync(now.AddDays(-1));
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
}

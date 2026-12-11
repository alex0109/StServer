using Domain.Entities;
using Domain.Utility.Notification;
using System.Text.Json;

namespace Application.Interfaces;

// A reminder waiting for Telegram, with where it goes. ChatId is null when the chat was unlinked since.
// PeriodKey is the day or week the reminder is for, which picks the voice it speaks in
public sealed record TelegramDelivery(
    Guid NotificationId,
    Guid UserId,
    NotificationType Type,
    JsonDocument Data,
    DateTime CreatedAt,
    int Attempts,
    long? ChatId,
    bool Blocked,
    string Language,
    string? PeriodKey = null);

public interface ITelegramRepository
{
    Task<TelegramLink?> GetLinkByUserAsync(Guid userId);
    Task<TelegramLink?> GetLinkByChatAsync(long chatId);
    Task AddLinkAsync(TelegramLink link);
    void RemoveLink(TelegramLink link);

    Task AddTokenAsync(TelegramLinkToken token);
    Task<TelegramLinkToken?> GetTokenByHashAsync(string tokenHash);
    Task<TelegramLinkToken?> GetTokenAsync(Guid tokenId);
    // A new link replaces the user's older ones that were never opened
    Task DeleteOpenTokensAsync(Guid userId);

    // False when Telegram delivered this update before
    Task<bool> TryAddUpdateAsync(long updateId, DateTime receivedAt);

    // Interface language of the user, null when they have no profile
    Task<string?> GetLanguageAsync(Guid userId);

    Task<List<TelegramDelivery>> GetDueDeliveriesAsync(DateTime now, int take);
    // Takes the row for one sender until the lease ends; false when another sender has it or it is done
    Task<bool> TryClaimAsync(Guid notificationId, DateTime now, DateTime leaseUntil);
    Task MarkSentAsync(Guid notificationId, DateTime sentAt);
    Task MarkFailedAsync(Guid notificationId, DateTime failedAt);
    Task RetryLaterAsync(Guid notificationId, int attempts, DateTime nextAttemptAt);
    Task MarkBlockedAsync(Guid userId, DateTime blockedAt);

    Task<int> DeleteUpdatesBeforeAsync(DateTime before);
    Task<int> DeleteTokensExpiredBeforeAsync(DateTime before);

    Task SaveChangesAsync();
}

// Background work of Telegram: Hangfire in the app, nothing or inline in tests
public interface ITelegramJobs
{
    Task ProcessUpdateAsync(string update);
    void DeliverSoon();
}

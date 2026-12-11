using Application.Interfaces;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class TelegramRepository : ITelegramRepository
{
    private readonly AppDbContext _db;

    public TelegramRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<TelegramLink?> GetLinkByUserAsync(Guid userId) =>
        _db.TelegramLinks.FirstOrDefaultAsync(x => x.UserId == userId);

    public Task<TelegramLink?> GetLinkByChatAsync(long chatId) =>
        _db.TelegramLinks.FirstOrDefaultAsync(x => x.ChatId == chatId);

    public async Task AddLinkAsync(TelegramLink link) => await _db.TelegramLinks.AddAsync(link);

    public void RemoveLink(TelegramLink link) => _db.TelegramLinks.Remove(link);

    public async Task AddTokenAsync(TelegramLinkToken token) => await _db.TelegramLinkTokens.AddAsync(token);

    public Task<TelegramLinkToken?> GetTokenByHashAsync(string tokenHash) =>
        _db.TelegramLinkTokens.FirstOrDefaultAsync(x => x.TokenHash == tokenHash);

    public Task<TelegramLinkToken?> GetTokenAsync(Guid tokenId) =>
        _db.TelegramLinkTokens.FirstOrDefaultAsync(x => x.Id == tokenId);

    public Task DeleteOpenTokensAsync(Guid userId) =>
        _db.TelegramLinkTokens.Where(x => x.UserId == userId && x.UsedAt == null).ExecuteDeleteAsync();

    public async Task<bool> TryAddUpdateAsync(long updateId, DateTime receivedAt)
    {
        // A plain insert: the primary key turns a repeated delivery into a no-op, even from two servers at once
        var rows = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO "TelegramUpdates" ("UpdateId", "ReceivedAt") VALUES ({updateId}, {receivedAt}) ON CONFLICT DO NOTHING""");
        return rows == 1;
    }

    public Task<string?> GetLanguageAsync(Guid userId) =>
        _db.UserProfiles.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => (string?)x.InterfaceLanguage)
            .FirstOrDefaultAsync();

    public async Task<List<TelegramDelivery>> GetDueDeliveriesAsync(DateTime now, int take)
    {
        var rows = await (
                from notification in _db.UserNotifications.AsNoTracking()
                where notification.TelegramQueuedAt != null
                      && notification.TelegramSentAt == null
                      && notification.TelegramFailedAt == null
                      && (notification.TelegramNextAttemptAt == null || notification.TelegramNextAttemptAt <= now)
                join link in _db.TelegramLinks.AsNoTracking() on notification.UserId equals link.UserId into links
                from link in links.DefaultIfEmpty()
                join profile in _db.UserProfiles.AsNoTracking() on notification.UserId equals profile.UserId into profiles
                from profile in profiles.DefaultIfEmpty()
                orderby notification.CreatedAt
                select new
                {
                    notification.Id,
                    notification.UserId,
                    notification.Type,
                    notification.PeriodKey,
                    notification.Data,
                    notification.CreatedAt,
                    notification.TelegramAttempts,
                    ChatId = link == null ? (long?)null : link.ChatId,
                    Blocked = link != null && link.BlockedAt != null,
                    Language = profile == null ? null : profile.InterfaceLanguage,
                })
            .Take(take)
            .ToListAsync();

        return rows
            .Select(x => new TelegramDelivery(x.Id, x.UserId, x.Type, x.Data, x.CreatedAt, x.TelegramAttempts, x.ChatId,
                x.Blocked, x.Language ?? "en-GB", x.PeriodKey))
            .ToList();
    }

    public async Task<bool> TryClaimAsync(Guid notificationId, DateTime now, DateTime leaseUntil) =>
        await _db.UserNotifications
            .Where(x => x.Id == notificationId
                        && x.TelegramSentAt == null
                        && x.TelegramFailedAt == null
                        && (x.TelegramNextAttemptAt == null || x.TelegramNextAttemptAt <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.TelegramNextAttemptAt, leaseUntil)) == 1;

    public Task MarkSentAsync(Guid notificationId, DateTime sentAt) =>
        _db.UserNotifications.Where(x => x.Id == notificationId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.TelegramSentAt, sentAt)
                .SetProperty(x => x.TelegramNextAttemptAt, (DateTime?)null));

    public Task MarkFailedAsync(Guid notificationId, DateTime failedAt) =>
        _db.UserNotifications.Where(x => x.Id == notificationId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.TelegramFailedAt, failedAt)
                .SetProperty(x => x.TelegramNextAttemptAt, (DateTime?)null));

    public Task RetryLaterAsync(Guid notificationId, int attempts, DateTime nextAttemptAt) =>
        _db.UserNotifications.Where(x => x.Id == notificationId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.TelegramAttempts, attempts)
                .SetProperty(x => x.TelegramNextAttemptAt, nextAttemptAt));

    public Task MarkBlockedAsync(Guid userId, DateTime blockedAt) =>
        _db.TelegramLinks.Where(x => x.UserId == userId && x.BlockedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.BlockedAt, blockedAt));

    public Task<int> DeleteUpdatesBeforeAsync(DateTime before) =>
        _db.TelegramUpdates.Where(x => x.ReceivedAt < before).ExecuteDeleteAsync();

    public Task<int> DeleteTokensExpiredBeforeAsync(DateTime before) =>
        _db.TelegramLinkTokens.Where(x => x.ExpiresAt < before).ExecuteDeleteAsync();

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}

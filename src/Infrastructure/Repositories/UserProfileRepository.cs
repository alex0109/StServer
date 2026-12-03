using Application.Interfaces;
using Application.Notifications;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class UserProfileRepository : IUserProfileRepository
{
    private readonly AppDbContext _db;

    public UserProfileRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<UserProfile?> GetAsync(Guid userId) =>
        _db.UserProfiles.FirstOrDefaultAsync(x => x.UserId == userId);

    public async Task<Guid?> FindByReferralCodeAsync(string code) =>
        await _db.UserProfiles.AsNoTracking()
            .Where(x => x.ReferralCode == code)
            .Select(x => (Guid?)x.UserId)
            .FirstOrDefaultAsync();

    public async Task<string?> SetReferralCodeOnceAsync(Guid userId, string code)
    {
        try
        {
            await _db.UserProfiles
                .Where(x => x.UserId == userId && x.ReferralCode == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReferralCode, code));
        }
        catch (Exception e) when (e is DbUpdateException or Npgsql.PostgresException { SqlState: "23505" })
        {
            // The code was taken by someone else in the meantime
            return null;
        }

        return await _db.UserProfiles.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => x.ReferralCode)
            .FirstOrDefaultAsync();
    }

    public async Task AddAsync(UserProfile profile)
    {
        await _db.UserProfiles.AddAsync(profile);
    }

    public async Task<string?> GetTimeZoneAsync(Guid userId)
    {
        var fromProfile = await _db.UserProfiles.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => x.TimeZone)
            .FirstOrDefaultAsync();

        return fromProfile ?? await _db.UserNotificationSettings.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => x.TimeZone)
            .FirstOrDefaultAsync();
    }

    public Task<List<NotificationRecipient>> GetRecipientsPageAsync(int skip, int take) =>
        (from profile in _db.UserProfiles.AsNoTracking()
         where profile.TimeZone != null
         join settings in _db.UserNotificationSettings.AsNoTracking() on profile.UserId equals settings.UserId into joined
         from settings in joined.DefaultIfEmpty()
         join telegram in _db.TelegramLinks.AsNoTracking() on profile.UserId equals telegram.UserId into chats
         from telegram in chats.DefaultIfEmpty()
         orderby profile.UserId
         select new NotificationRecipient(
             profile.UserId,
             profile.TimeZone!,
             profile.InterfaceLanguage,
             settings == null ? null : settings.Email,
             settings != null && settings.EmailDailyReminder,
             settings != null && settings.EmailWeeklyDigest,
             settings != null && settings.EmailStreakReminder,
             profile.DailyReminderHour,
             profile.StreakReminderHour,
             telegram != null && telegram.BlockedAt == null,
             settings != null && settings.TelegramDailyReminder,
             settings != null && settings.TelegramWeeklyDigest,
             settings != null && settings.TelegramStreakReminder,
             settings != null && settings.TelegramGroups))
        .Skip(skip)
        .Take(take)
        .ToListAsync();

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}

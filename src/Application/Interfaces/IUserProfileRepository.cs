using Application.Notifications;
using Domain.Entities;

namespace Application.Interfaces;

public interface IUserProfileRepository
{
    Task<UserProfile?> GetAsync(Guid userId);
    Task AddAsync(UserProfile profile);

    // The profile's time zone, or the legacy copy in the reminder settings while a profile is missing
    Task<string?> GetTimeZoneAsync(Guid userId);

    // For the reminder job: users with a time zone, ordered by id, with their email settings
    Task<List<NotificationRecipient>> GetRecipientsPageAsync(int skip, int take);

    // Whose code it is; null for a code nobody has
    Task<Guid?> FindByReferralCodeAsync(string code);
    // Sets the code only if the user has none yet, then returns the one they have: two requests at once agree
    Task<string?> SetReferralCodeOnceAsync(Guid userId, string code);
    Task SaveChangesAsync();
}

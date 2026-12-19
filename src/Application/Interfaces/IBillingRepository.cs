using Domain.Entities;
using Domain.Utility.Subscription;

namespace Application.Interfaces;

public interface IBillingRepository
{
    Task<UserSubscription?> GetSubscriptionAsync(Guid userId);
    Task<UserSubscription?> FindByProviderSubscriptionAsync(SubscriptionProvider provider, string subscriptionId);
    Task AddSubscriptionAsync(UserSubscription subscription);
    void RemoveSubscription(UserSubscription subscription);
    Task<List<UserSubscription>> ListSubscriptionsAsync(int take);

    // The Duo a payer invites to, the one a user is a member of, the one an invite link opens
    Task<DuoMembership?> GetDuoAsync(Guid payerUserId);
    Task<DuoMembership?> FindDuoByMemberAsync(Guid memberUserId);
    Task<DuoMembership?> FindDuoByInviteAsync(string tokenHash);
    Task AddDuoAsync(DuoMembership duo);
    // Takes the seat in one statement, only while the link is still open and the seat free:
    // of two people joining at once, one gets it and the other is told the link is gone
    Task<bool> TryJoinDuoAsync(Guid payerUserId, string tokenHash, Guid memberUserId, string? memberEmail, DateTime now);

    // False when the same provider event is already stored
    Task<bool> TryAddEventAsync(SubscriptionEvent subscriptionEvent);
    Task<SubscriptionEvent?> GetEventAsync(Guid eventId);

    Task SaveChangesAsync();
}

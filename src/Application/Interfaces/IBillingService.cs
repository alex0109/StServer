using Application.Billing;
using Application.DTOs.Billing;

namespace Application.Interfaces;

public interface IBillingService
{
    // Checks, stores and queues a webhook; the change itself is made in the background
    Task<WebhookOutcome> ReceiveWebhookAsync(string provider, string? signature, byte[] body);

    // Applies a stored event once; safe to run again
    Task ProcessEventAsync(Guid eventId);

    Task<string> CreateCheckoutAsync(BillingPlan plan, BillingInterval interval, string? language);

    // The provider's page where a paid plan is managed; changePlan opens it on switching plans
    Task<string> CreatePortalAsync(string? language, bool changePlan = false);

    Task<BillingStatusDto> GetStatusAsync();

    // Header name a provider signs with, null for an unknown provider
    string? SignatureHeaderOf(string provider);
}

// Plans with prices and what each tier gives; public, so it holds nothing about a user
public interface IBillingCatalog
{
    Task<BillingPlansDto> GetPlansAsync(CancellationToken cancellationToken = default);
}

// Background work for billing, Hangfire in the app
public interface IBillingJobs
{
    void ProcessEvent(Guid eventId);
}

// Inviting the second person of a Duo and leaving one; every call is about the signed in user
public interface IDuoService
{
    Task<DuoStatusDto> GetAsync();
    Task<DuoInviteDto> CreateInviteAsync();
    Task CancelInviteAsync();
    Task<DuoInvitePreviewDto> PreviewAsync(string token);
    Task JoinAsync(string token);
    Task RemoveMemberAsync();
    Task LeaveAsync();
}

public interface ISubscriptionAdminService
{
    Task<List<AdminSubscriptionDto>> ListAsync(int take, CancellationToken cancellationToken = default);
    Task<AdminSubscriptionDto> GrantAsync(SubscriptionGrantDto dto);
    // Only hand-made grants; false when there is none
    Task<bool> RevokeAsync(Guid userId);
}

// Promo codes for the admin panel; they live in the billing provider
public interface IPromoCodeAdminService
{
    Task<AdminPromoCodesDto> ListAsync(CancellationToken cancellationToken = default);

    Task<PromoBatchCreatedDto> CreateAsync(PromoBatchCreateDto dto, CancellationToken cancellationToken = default);

    // Switches off every code of a batch; returns how many were still on
    Task<int> DeactivateAsync(string id, CancellationToken cancellationToken = default);
}

// Prepaid AI credits of the current user
public interface ICreditService
{
    Task<CreditPricingDto> GetPricingAsync();
    Task<CreditWalletDto> GetWalletAsync();
    Task<CreditHistoryDto> GetHistoryAsync(int page, int pageSize);
    Task<CreditWalletDto> SetAutoUseAsync(bool enabled);
    // The provider's checkout for a pack
    Task<string> CreateCheckoutAsync(string? packId, string? language);
    // A purchase or refund from a webhook; returns why nothing changed, or null
    Task<string?> ApplyAsync(CreditEvent credit);
}

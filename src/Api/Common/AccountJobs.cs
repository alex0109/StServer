using Application.Interfaces;
using Application.Jobs;
using Domain.Utility.Subscription;
using Hangfire;

namespace Api.Common;

// Hangfire keeps only the user id; failed runs are retried with growing delays (its default, 10 times)
public sealed class HangfireAccountJobs : IAccountJobs
{
    private readonly IBackgroundJobClient _jobs;

    public HangfireAccountJobs(IBackgroundJobClient jobs)
    {
        _jobs = jobs;
    }

    public void DeleteAuthUser(Guid userId) => _jobs.Enqueue<DeleteAuthUserJob>(x => x.Run(userId));

    public void DeleteBillingCustomer(SubscriptionProvider provider, string customerId) =>
        _jobs.Enqueue<DeleteBillingCustomerJob>(x => x.Run(provider, customerId));

    public void DeletePodcastAudio(Guid userId) => _jobs.Enqueue<DeletePodcastAudioJob>(x => x.Run(userId));
}

// Recording takes minutes and costs money: a failure is stored for the user to retry, not retried here
public sealed class HangfirePodcastJobs : IPodcastJobs
{
    private readonly IBackgroundJobClient _jobs;

    public HangfirePodcastJobs(IBackgroundJobClient jobs)
    {
        _jobs = jobs;
    }

    public void RecordAudio(Guid podcastId) => _jobs.Enqueue<PodcastAudioJob>(x => x.Run(podcastId));
}

// Tests record podcasts by running the job themselves
public sealed class NoPodcastJobs : IPodcastJobs
{
    public void RecordAudio(Guid podcastId)
    {
    }
}

public sealed class HangfireBillingJobs : IBillingJobs
{
    private readonly IBackgroundJobClient _jobs;

    public HangfireBillingJobs(IBackgroundJobClient jobs)
    {
        _jobs = jobs;
    }

    public void ProcessEvent(Guid eventId) => _jobs.Enqueue<BillingEventJob>(x => x.Run(eventId));
}

// Tests run without Hangfire: nothing to delete outside the database there
public sealed class NoAccountJobs : IAccountJobs
{
    public void DeletePodcastAudio(Guid userId)
    {
    }

    public void DeleteAuthUser(Guid userId)
    {
    }

    public void DeleteBillingCustomer(SubscriptionProvider provider, string customerId)
    {
    }
}

// Tests run without Hangfire: events wait in the log, a test applies them itself
public sealed class NoBillingJobs : IBillingJobs
{
    public void ProcessEvent(Guid eventId)
    {
    }
}

public sealed class HangfireEssayJobs : IEssayJobs
{
    private readonly IBackgroundJobClient _jobs;

    public HangfireEssayJobs(IBackgroundJobClient jobs)
    {
        _jobs = jobs;
    }

    public void Review(Guid reviewId) => _jobs.Enqueue<EssayReviewJob>(x => x.Run(reviewId));
}

public sealed class HangfireEssayAudioJobs : IEssayAudioJobs
{
    private readonly IBackgroundJobClient _jobs;

    public HangfireEssayAudioJobs(IBackgroundJobClient jobs)
    {
        _jobs = jobs;
    }

    public void Record(Guid reviewId) => _jobs.Enqueue<EssayAudioJob>(x => x.Run(reviewId));
}

// Tests record essays by running the job themselves
public sealed class NoEssayAudioJobs : IEssayAudioJobs
{
    public void Record(Guid reviewId)
    {
    }
}

// Tests run the review job themselves
public sealed class NoEssayJobs : IEssayJobs
{
    public void Review(Guid reviewId)
    {
    }
}

public sealed class HangfireCopySyncJobs : ICopySyncJobs
{
    private readonly IBackgroundJobClient _jobs;

    public HangfireCopySyncJobs(IBackgroundJobClient jobs)
    {
        _jobs = jobs;
    }

    public void SyncSource(Domain.Utility.Material.SyncSourceType type, Guid sourceId) =>
        _jobs.Enqueue<CopySyncJob>(x => x.SyncSource(type, sourceId));
}

// Tests update copies by calling the sync service themselves
public sealed class NoCopySyncJobs : ICopySyncJobs
{
    public void SyncSource(Domain.Utility.Material.SyncSourceType type, Guid sourceId)
    {
    }
}

// Updates are handled in the background, so Telegram gets its answer at once; the update itself is the argument
public sealed class HangfireTelegramJobs : ITelegramJobs
{
    private readonly IBackgroundJobClient _jobs;

    public HangfireTelegramJobs(IBackgroundJobClient jobs)
    {
        _jobs = jobs;
    }

    public Task ProcessUpdateAsync(string update)
    {
        _jobs.Enqueue<TelegramJob>(x => x.ProcessUpdate(update));
        return Task.CompletedTask;
    }

    public void DeliverSoon() => _jobs.Enqueue<TelegramJob>(x => x.Deliver());
}

// Tests see what an update does in the same request; sending is driven by the tests themselves
public sealed class InlineTelegramJobs : ITelegramJobs
{
    private readonly IServiceProvider _services;

    public InlineTelegramJobs(IServiceProvider services)
    {
        _services = services;
    }

    public Task ProcessUpdateAsync(string update) =>
        _services.GetRequiredService<ITelegramBotService>().HandleJsonAsync(update);

    public void DeliverSoon()
    {
    }
}

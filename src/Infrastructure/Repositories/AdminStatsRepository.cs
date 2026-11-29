using Application.DTOs.Admin;
using Application.Interfaces;
using Domain.Utility.Ai;
using Domain.Utility.Attempt;
using Domain.Utility.Library;
using Domain.Utility.Podcast;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using MaterialPodcast = Domain.Entities.MaterialPodcast;

namespace Infrastructure.Repositories;

// Read-only counts for the admin panel. Everything is grouped by the database; only small
// per-user and per-day lists come back
public class AdminStatsRepository : IAdminStatsRepository
{
    private readonly AppDbContext _db;

    public AdminStatsRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<AdminOverviewRaw> GetOverviewAsync(DateTime since, DateTime monthStart, DateTime previousMonthStart)
    {
        // A user is first seen at the earliest trace they left anywhere
        var firstSeen = new Dictionary<Guid, DateTime>();
        void Merge(IEnumerable<(Guid UserId, DateTime At)> rows)
        {
            foreach (var (userId, at) in rows)
                firstSeen[userId] = firstSeen.TryGetValue(userId, out var known) && known <= at ? known : at;
        }

        Merge((await _db.Materials.GroupBy(x => x.UserId).Select(g => new { g.Key, At = g.Min(x => x.CreatedAt) }).ToListAsync()).Select(x => (x.Key, x.At)));
        Merge((await _db.UserNotificationSettings.Select(x => new { x.UserId, x.CreatedAt }).ToListAsync()).Select(x => (x.UserId, x.CreatedAt)));
        Merge((await _db.AiUsages.GroupBy(x => x.UserId).Select(g => new { g.Key, At = g.Min(x => x.CreatedAt) }).ToListAsync()).Select(x => (x.Key, x.At)));
        Merge((await _db.AiUsageMonthly.GroupBy(x => x.UserId).Select(g => new { g.Key, Month = g.Min(x => x.Year * 12 + x.Month - 1) }).ToListAsync())
            .Select(x => (x.Key, new DateTime(x.Month / 12, x.Month % 12 + 1, 1, 0, 0, 0, DateTimeKind.Utc))));
        Merge((await _db.Attempts.GroupBy(x => x.UserId).Select(g => new { g.Key, At = g.Min(x => x.StartedAt) }).ToListAsync()).Select(x => (x.Key, x.At)));
        Merge((await _db.FlashcardReviews.GroupBy(x => x.UserId).Select(g => new { g.Key, At = g.Min(x => x.ReviewedAt) }).ToListAsync()).Select(x => (x.Key, x.At)));
        Merge((await _db.LibraryRequests.GroupBy(x => x.UserId).Select(g => new { g.Key, At = g.Min(x => x.CreatedAt) }).ToListAsync()).Select(x => (x.Key, x.At)));
        Merge((await _db.UserSubscriptions.Select(x => new { x.UserId, x.CreatedAt }).ToListAsync()).Select(x => (x.UserId, x.CreatedAt)));

        // Active means studied, used AI or wrote something that day
        var active = new HashSet<(Guid, DateOnly)>();
        void Add(IEnumerable<(Guid UserId, DateTime Day)> rows)
        {
            foreach (var (userId, day) in rows) active.Add((userId, DateOnly.FromDateTime(day)));
        }

        Add((await _db.Attempts.Where(x => x.StartedAt >= since).Select(x => new { x.UserId, Day = x.StartedAt.Date }).Distinct().ToListAsync()).Select(x => (x.UserId, x.Day)));
        Add((await _db.FlashcardReviews.Where(x => x.ReviewedAt >= since).Select(x => new { x.UserId, Day = x.ReviewedAt.Date }).Distinct().ToListAsync()).Select(x => (x.UserId, x.Day)));
        Add((await _db.AiUsages.Where(x => x.CreatedAt >= since).Select(x => new { x.UserId, Day = x.CreatedAt.Date }).Distinct().ToListAsync()).Select(x => (x.UserId, x.Day)));
        Add((await _db.Materials.Where(x => x.UpdatedAt >= since).Select(x => new { x.UserId, Day = x.UpdatedAt.Date }).Distinct().ToListAsync()).Select(x => (x.UserId, x.Day)));
        Add((await _db.Notes.Where(x => x.UpdatedAt >= since).Select(x => new { x.UserId, Day = x.UpdatedAt.Date }).Distinct().ToListAsync()).Select(x => (x.UserId, x.Day)));

        var content = new AdminContentDto(
            Materials: await _db.Materials.CountAsync(),
            Notes: await _db.Notes.CountAsync(),
            Questions: await _db.Questions.CountAsync(x => x.IsActive && x.DeletedAt == null),
            Dictionaries: await _db.Dictionaries.CountAsync(),
            Words: await _db.DictionaryEntries.CountAsync(),
            Tags: await _db.Tags.CountAsync(),
            FinishedAttempts: await _db.Attempts.CountAsync(x => x.AttemptStatus == AttemptStatus.Finished),
            FlashcardReviews: await _db.FlashcardReviews.CountAsync(),
            ActiveShares: await _db.MaterialShares.CountAsync(x => x.RevokedAt == null));

        var library = new AdminLibraryDto(
            Published: await _db.LibraryItems.CountAsync(x => x.Status == LibraryItemStatus.Published),
            PendingRequests: await _db.LibraryRequests.CountAsync(x => x.Status == LibraryRequestStatus.Pending),
            Imports: await _db.LibraryItems.SumAsync(x => (int?)x.ImportsCount) ?? 0,
            RequestsLast30Days: await _db.LibraryRequests.CountAsync(x => x.CreatedAt >= since));

        var feedback = new AdminFeedbackDto(
            ThisMonth: await _db.FeedbackSubmissions.CountAsync(x => x.CreatedAt >= monthStart),
            LastMonth: await _db.FeedbackSubmissions.CountAsync(x => x.CreatedAt >= previousMonthStart && x.CreatedAt < monthStart));

        return new AdminOverviewRaw(
            firstSeen,
            active.Select(x => (x.Item1, x.Item2)).ToList(),
            content,
            library,
            feedback,
            await ByDayAsync(_db.Attempts.Where(x => x.AttemptStatus == AttemptStatus.Finished && x.FinishedAt >= since).Select(x => x.FinishedAt!.Value)),
            await ByDayAsync(_db.FlashcardReviews.Where(x => x.ReviewedAt >= since).Select(x => x.ReviewedAt)),
            await ByDayAsync(_db.Materials.Where(x => x.CreatedAt >= since).Select(x => x.CreatedAt)),
            await ByDayAsync(_db.AiUsages.Where(x => x.CreatedAt >= since && x.Status != AiUsageStatus.Pending).Select(x => x.CreatedAt)));
    }

    public async Task<List<AiUsageGroupRow>> GetAiUsageAsync(DateTime since)
    {
        var rows = await _db.AiUsages
            .Where(x => x.CreatedAt >= since)
            .GroupBy(x => new { Day = x.CreatedAt.Date, x.Feature, x.Provider, x.Model, x.UserId, x.Status })
            .Select(g => new
            {
                g.Key.Day, g.Key.Feature, g.Key.Provider, g.Key.Model, g.Key.UserId, g.Key.Status,
                Requests = g.Count(),
                InputTokens = g.Sum(x => x.InputTokens),
                OutputTokens = g.Sum(x => x.OutputTokens),
            })
            .ToListAsync();

        return rows
            .Select(x => new AiUsageGroupRow(DateOnly.FromDateTime(x.Day), x.Feature, x.Provider, x.Model, x.UserId, x.Status, x.Requests, x.InputTokens, x.OutputTokens))
            .ToList();
    }

    public async Task<List<AiUsageGroupRow>> GetAiUsageTotalsAsync()
    {
        var rows = await _db.AiUsages
            .GroupBy(x => new { x.Feature, x.Provider, x.Model, x.Status })
            .Select(g => new
            {
                g.Key.Feature, g.Key.Provider, g.Key.Model, g.Key.Status,
                Requests = g.Count(),
                InputTokens = g.Sum(x => x.InputTokens),
                OutputTokens = g.Sum(x => x.OutputTokens),
            })
            .ToListAsync();

        return rows
            .Select(x => new AiUsageGroupRow(default, x.Feature, x.Provider, x.Model, Guid.Empty, x.Status, x.Requests, x.InputTokens, x.OutputTokens))
            .ToList();
    }

    public async Task<List<AiMonthlyRow>> GetAiMonthlyAsync()
    {
        var rows = await _db.AiUsageMonthly
            .GroupBy(x => new { x.Provider, x.Model })
            .Select(g => new
            {
                g.Key.Provider, g.Key.Model,
                Requests = g.Sum(x => x.Requests),
                Failed = g.Sum(x => x.FailedRequests),
                InputTokens = g.Sum(x => x.InputTokens),
                OutputTokens = g.Sum(x => x.OutputTokens),
            })
            .ToListAsync();

        return rows.Select(x => new AiMonthlyRow(x.Provider, x.Model, x.Requests, x.Failed, x.InputTokens, x.OutputTokens)).ToList();
    }

    private static async Task<Dictionary<DateOnly, int>> ByDayAsync(IQueryable<DateTime> moments)
    {
        var rows = await moments.GroupBy(x => x.Date).Select(g => new { Day = g.Key, Count = g.Count() }).ToListAsync();
        return rows.ToDictionary(x => DateOnly.FromDateTime(x.Day), x => x.Count);
    }

    public async Task<int> CountManualAcceptsAsync(DateTime since)
    {
        return await _db.Results.CountAsync(r => r.OverriddenAt != null && r.OverriddenAt >= since);
    }

    public async Task<AdminReferralRaw> GetReferralsAsync(int topReferrers)
    {
        var signUps = await _db.UserProfiles.AsNoTracking()
            .Where(p => p.ReferredByUserId != null && p.ReferredAt != null)
            .Select(p => p.ReferredAt!.Value)
            .ToListAsync();

        var cards = await _db.ShareCards.AsNoTracking().Select(c => c.CreatedAt).ToListAsync();
        var active = await _db.ShareCards.CountAsync(c => c.RevokedAt == null);

        var top = await _db.UserProfiles.AsNoTracking()
            .Where(p => p.ReferredByUserId != null)
            .GroupBy(p => p.ReferredByUserId!.Value)
            .Select(g => new { UserId = g.Key, SignUps = g.Count() })
            .OrderByDescending(x => x.SignUps)
            .Take(topReferrers)
            .ToListAsync();

        var ids = top.Select(x => x.UserId).ToList();
        var nicknames = await _db.UserProfiles.AsNoTracking()
            .Where(p => ids.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.Nickname);
        var cardCounts = await _db.ShareCards.AsNoTracking()
            .Where(c => ids.Contains(c.UserId))
            .GroupBy(c => c.UserId)
            .ToDictionaryAsync(g => g.Key, g => g.Count());

        return new AdminReferralRaw(
            signUps,
            cards,
            active,
            top.Select(x => new AdminReferrerDto(
                x.UserId, nicknames.GetValueOrDefault(x.UserId), x.SignUps, cardCounts.GetValueOrDefault(x.UserId))).ToList());
    }

    public async Task<AdminPodcastRaw> GetPodcastsAsync(DateTime staleBefore, int take)
    {
        var podcasts = _db.MaterialPodcasts.AsNoTracking();

        var ready = await podcasts
            .Where(x => x.Status == PodcastStatus.Ready)
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Seconds = g.Sum(x => x.DurationSeconds) })
            .FirstOrDefaultAsync();
        var generating = await podcasts.CountAsync(x => x.Status == PodcastStatus.Generating && x.UpdatedAt >= staleBefore);
        var failed = await podcasts.CountAsync(x =>
            x.Status == PodcastStatus.Failed || (x.Status == PodcastStatus.Generating && x.UpdatedAt < staleBefore));
        var storageBytes = await podcasts.Where(x => x.AudioPath != null).SumAsync(x => (long?)x.AudioSize) ?? 0;

        // Sorted while still in SQL: EF can't order by a field of a record built by its constructor
        var languages = (await podcasts
                .GroupBy(x => x.Language)
                .Select(g => new { Language = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .ToListAsync())
            .Select(x => new AdminPodcastLanguageDto(x.Language, x.Count))
            .ToList();

        var recent = await Items(podcasts.OrderByDescending(x => x.CreatedAt), take);
        var failures = await Items(
            podcasts
                .Where(x => x.Status == PodcastStatus.Failed || (x.Status == PodcastStatus.Generating && x.UpdatedAt < staleBefore))
                .OrderByDescending(x => x.UpdatedAt),
            take);

        return new AdminPodcastRaw(ready?.Count ?? 0, generating, failed, ready?.Seconds ?? 0, storageBytes, languages, recent, failures);
    }

    // The script stays in the database: the list needs only the facts about each podcast
    private static Task<List<AdminPodcastItemDto>> Items(IQueryable<MaterialPodcast> podcasts, int take) =>
        podcasts
            .Take(take)
            .Select(x => new AdminPodcastItemDto(
                x.Id, x.UserId, x.Language, x.Status, x.DurationSeconds, x.AudioSize, x.Error, x.CreatedAt, x.UpdatedAt))
            .ToListAsync();

    public async Task<List<SpeechUsageGroupRow>> GetSpeechUsageAsync(DateTime since)
    {
        var rows = await _db.SpeechUsages
            .Where(x => x.CreatedAt >= since)
            .GroupBy(x => new { Day = x.CreatedAt.Date, x.Succeeded })
            .Select(g => new { g.Key.Day, g.Key.Succeeded, Recordings = g.Count(), Characters = g.Sum(x => (long)x.Characters) })
            .ToListAsync();

        return rows.Select(x => new SpeechUsageGroupRow(DateOnly.FromDateTime(x.Day), x.Succeeded, x.Recordings, x.Characters)).ToList();
    }

    public async Task<List<SpeechUsageGroupRow>> GetSpeechUsageTotalsAsync()
    {
        var rows = await _db.SpeechUsages
            .GroupBy(x => x.Succeeded)
            .Select(g => new { Succeeded = g.Key, Recordings = g.Count(), Characters = g.Sum(x => (long)x.Characters) })
            .ToListAsync();

        return rows.Select(x => new SpeechUsageGroupRow(default, x.Succeeded, x.Recordings, x.Characters)).ToList();
    }

    public async Task<List<AiCostRow>> GetAiCostsAsync(DateTime since)
    {
        var rows = await _db.AiUsages
            .Where(x => x.CreatedAt >= since && x.Status == AiUsageStatus.Succeeded)
            .GroupBy(x => new { x.Feature, x.IsFallback, HasCost = x.EstimatedCost != null })
            .Select(g => new
            {
                g.Key.Feature,
                g.Key.IsFallback,
                g.Key.HasCost,
                Requests = g.Count(),
                Units = g.Sum(x => (long)x.Units),
                Cost = g.Sum(x => x.EstimatedCost ?? 0),
            })
            .ToListAsync();

        return rows.Select(x => new AiCostRow(x.Feature, x.IsFallback, x.HasCost, x.Requests, x.Units, x.Cost)).ToList();
    }

    public async Task<List<AiUserCostRow>> GetUserCostsAsync(DateTime since, decimal speechPerMillion, int take)
    {
        var ai = await _db.AiUsages
            .Where(x => x.CreatedAt >= since && x.Status != AiUsageStatus.Failed)
            .GroupBy(x => x.UserId)
            .Select(g => new { UserId = g.Key, Cost = g.Sum(x => x.EstimatedCost ?? 0) })
            .ToListAsync();
        var voices = await _db.SpeechUsages
            .Where(x => x.CreatedAt >= since)
            .GroupBy(x => x.UserId)
            .Select(g => new { UserId = g.Key, Characters = g.Sum(x => (long)x.Characters) })
            .ToListAsync();

        return ai.Select(x => (x.UserId, x.Cost))
            .Concat(voices.Select(x => (x.UserId, Cost: x.Characters / 1_000_000m * speechPerMillion)))
            .GroupBy(x => x.UserId)
            .Select(g => new AiUserCostRow(g.Key, g.Sum(x => x.Cost)))
            .OrderByDescending(x => x.Cost)
            .Take(take)
            .ToList();
    }

    public async Task<(int Sold, int Spent)> GetCreditFlowAsync(DateTime since)
    {
        var sold = await _db.CreditTransactions
            .Where(x => x.CreatedAt >= since && x.Reason == CreditReason.Purchase)
            .SumAsync(x => x.Delta);
        var spent = await _db.CreditTransactions
            .Where(x => x.CreatedAt >= since && (x.Reason == CreditReason.Spend || x.Reason == CreditReason.Return))
            .SumAsync(x => x.Delta);
        return (sold, -spent);
    }
}

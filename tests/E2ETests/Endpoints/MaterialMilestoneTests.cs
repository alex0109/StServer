using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Flashcard;
using Application.Interfaces;
using Application.Jobs;
using Domain.Entities;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Milestone;
using Domain.Utility.Review;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Milestones on a real database: awarded once under concurrency, and history told apart from news.
// Every test has its own user, so they can run in parallel on the shared database
public class MaterialMilestoneTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public MaterialMilestoneTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private sealed record Seeded(Guid MaterialId, Guid DictionaryId, Guid EntryId);

    // A word reviewed on three days in a row a month ago, written straight into the tables as older data is
    private async Task<Seeded> SeedOldStudyAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var start = DateTime.UtcNow.Date.AddDays(-30).AddHours(12);

        var material = new Material
        {
            Id = Guid.NewGuid(), UserId = userId, Title = "Norsk", Type = MaterialType.course, Status = MaterialStatus.inprocess,
            IsActive = true, CreatedAt = start.AddDays(-1), UpdatedAt = start.AddDays(-1),
        };
        var dictionary = new Dictionary { Id = Guid.NewGuid(), UserId = userId, Material = material, Title = "Ord", CreatedAt = start };
        var entry = new DictionaryEntry
        {
            Id = Guid.NewGuid(), Dictionary = dictionary, Term = "hund", Translation = "dog", CreatedAt = start,
            Progress = new DictionaryEntryProgress
            {
                UserId = userId, Algorithm = FlashcardAlgorithm.Fsrs, State = FlashcardState.Review, Stability = 3,
                Due = DateTime.UtcNow.AddDays(-1), LastReviewAt = start.AddDays(2), Reps = 3, CreatedAt = start,
            },
        };
        var reviews = Enumerable.Range(0, 3).Select(day => new FlashcardReview
        {
            Id = Guid.NewGuid(), UserId = userId, Entry = entry, Rating = ReviewRating.Good, ReviewedAt = start.AddDays(day),
            PrevState = day == 0 ? FlashcardState.New : FlashcardState.Review, PrevStability = day,
        });

        db.Materials.Add(material);
        db.Dictionaries.Add(dictionary);
        db.DictionaryEntries.Add(entry);
        db.FlashcardReviews.AddRange(reviews);
        await db.SaveChangesAsync(Ct);

        return new Seeded(material.Id, dictionary.Id, entry.Id);
    }

    private async Task<List<MaterialMilestone>> MilestonesAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.MaterialMilestones.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.AchievedAt)
            .ToListAsync(Ct);
    }

    private async Task RunJobsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await ActivatorUtilities.CreateInstance<MaterialActivityBackfillJob>(scope.ServiceProvider).Run();
        await ActivatorUtilities.CreateInstance<MaterialDailyStatJob>(scope.ServiceProvider).Run();
    }

    [Fact]
    public async Task History_IsBackfilled_AndComingBackNowIsNews()
    {
        var userId = Guid.NewGuid();
        var seeded = await SeedOldStudyAsync(userId);

        await RunJobsAsync();

        var history = await MilestonesAsync(userId);
        history.Select(x => (x.Type, x.Threshold)).ShouldBe([(MilestoneType.FirstSession, 1), (MilestoneType.Streak, 3)]);
        history.ShouldAllBe(x => x.IsBackfilled && x.MaterialId == seeded.MaterialId);

        // A month later the word is reviewed again, live
        var client = _factory.CreateAuthenticatedClient(userId);
        var session = await (await client.PostAsJsonAsync($"/api/dictionaries/{seeded.DictionaryId}/flashcards/sessions",
            new FlashcardSessionCreateDto { Mode = FlashcardSessionMode.All }, JsonOptions, Ct))
            .Content.ReadFromJsonAsync<FlashcardSessionResponseDto>(JsonOptions, Ct);
        (await client.PostAsJsonAsync($"/api/dictionaries/flashcards/sessions/{session!.Id}/reviews",
            new FlashcardReviewCreateDto { Id = Guid.NewGuid(), EntryId = seeded.EntryId, Rating = ReviewRating.Good }, JsonOptions, Ct))
            .IsSuccessStatusCode.ShouldBeTrue();

        await RunJobsAsync();

        var all = await MilestonesAsync(userId);
        var returned = all.Single(x => x.Type == MilestoneType.Returned);
        returned.IsBackfilled.ShouldBeFalse();
        // Running everything again awards nothing more
        await RunJobsAsync();
        (await MilestonesAsync(userId)).Count.ShouldBe(all.Count);
    }

    [Fact]
    public async Task EvaluationsAtTheSameTime_AwardEachMilestoneOnce()
    {
        var userId = Guid.NewGuid();
        var seeded = await SeedOldStudyAsync(userId);
        using (var scope = _factory.Services.CreateScope())
            await ActivatorUtilities.CreateInstance<MaterialActivityBackfillJob>(scope.ServiceProvider).Run();

        // Eight evaluations of the same material at once, each in its own request scope and connection
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var scope = _factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IMilestoneEvaluator>().EvaluateAsync(userId, seeded.MaterialId);
        }));

        var stored = await MilestonesAsync(userId);
        stored.Select(x => (x.Type, x.Threshold)).ShouldBeUnique();
        stored.Count.ShouldBe(2);
        // Exactly one evaluation reported each one as new
        results.Sum(x => x.Count).ShouldBe(stored.Count);
    }
}

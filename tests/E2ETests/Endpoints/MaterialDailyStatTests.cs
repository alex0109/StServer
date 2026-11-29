using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Dictionary;
using Application.DTOs.Flashcard;
using Application.DTOs.Material;
using Application.Interfaces;
using Application.Jobs;
using Domain.Entities;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Review;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// The daily stats job on a real database: same rows however often it runs, same numbers as the live "today".
// Every test has its own user, so they can run in parallel on the shared database
public class MaterialDailyStatTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public MaterialDailyStatTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private sealed record Studied(Guid MaterialId, Guid DictionaryId, Guid SessionId, List<Guid> ReviewIds);

    // A material with three words, all answered in one flashcard session
    private async Task<Studied> StudyAsync(HttpClient client)
    {
        var material = await ReadAsync<MaterialResponseDto>(await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Norsk", Type = MaterialType.course, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct));
        var dictionary = await ReadAsync<DictionaryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/materials/{material.Id}", new DictionaryCreateDto { Title = "Ord" }, JsonOptions, Ct));

        var entries = new List<Guid>();
        foreach (var term in new[] { "hund", "katt", "fisk" })
        {
            var entry = await ReadAsync<DictionaryEntryResponseDto>(await client.PostAsJsonAsync(
                $"/api/dictionaries/{dictionary.Id}/entries", new DictionaryEntryCreateDto { Term = term, Translation = term }, JsonOptions, Ct));
            entries.Add(entry.Id);
        }

        var session = await ReadAsync<FlashcardSessionResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/flashcards/sessions", new FlashcardSessionCreateDto { Mode = FlashcardSessionMode.All }, JsonOptions, Ct));

        var reviews = new List<Guid>();
        foreach (var (entryId, rating) in entries.Zip([ReviewRating.Good, ReviewRating.Again, ReviewRating.Good]))
        {
            var id = Guid.NewGuid();
            await ReadAsync<FlashcardReviewResponseDto>(await client.PostAsJsonAsync(
                $"/api/dictionaries/flashcards/sessions/{session.Id}/reviews",
                new FlashcardReviewCreateDto { Id = id, EntryId = entryId, Rating = rating }, JsonOptions, Ct));
            reviews.Add(id);
        }

        return new Studied(material.Id, dictionary.Id, session.Id, reviews);
    }

    private async Task<List<MaterialDailyStat>> RowsAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.MaterialDailyStats.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.MaterialId).ThenBy(x => x.LocalDate)
            .ToListAsync(Ct);
    }

    private async Task<int> RunAsync(bool nightly = false)
    {
        using var scope = _factory.Services.CreateScope();
        var job = ActivatorUtilities.CreateInstance<MaterialDailyStatJob>(scope.ServiceProvider);
        return nightly ? await job.RunNightly() : await job.Run();
    }

    private static object Values(MaterialDailyStat x) => new
    {
        x.MaterialId, x.LocalDate, x.Events, x.ActiveSeconds, x.Sessions, x.QuestionsAnswered, x.QuestionsCorrect,
        x.CardsReviewed, x.CardsRemembered, x.WordsAdded, x.WordsLearned, x.EssaysChecked, x.MasteryPercent,
    };

    [Fact]
    public async Task RunningTwice_GivesTheSameRows_AsTheLiveToday()
    {
        var userId = Guid.NewGuid();
        var studied = await StudyAsync(_factory.CreateAuthenticatedClient(userId));

        await RunAsync();
        var first = await RowsAsync(userId);
        await RunAsync();
        var second = await RowsAsync(userId);

        var row = first.ShouldHaveSingleItem();
        second.Select(Values).ShouldBe(first.Select(Values));
        row.MaterialId.ShouldBe(studied.MaterialId);
        row.Events.ShouldBe(6);
        row.WordsAdded.ShouldBe(3);
        row.CardsReviewed.ShouldBe(3);
        row.CardsRemembered.ShouldBe(2);
        row.Sessions.ShouldBe(1);

        using var scope = _factory.Services.CreateScope();
        var live = await scope.ServiceProvider.GetRequiredService<IMaterialDailyStatService>().TodayAsync(userId, studied.MaterialId);
        live.Date.ShouldBe(row.LocalDate);
        live.Events.ShouldBe(row.Events);
        live.ActiveSeconds.ShouldBe(row.ActiveSeconds);
        live.CardsRemembered.ShouldBe(row.CardsRemembered);
        live.MasteryPercent.ShouldBe(row.MasteryPercent);
    }

    [Fact]
    public async Task AnUndoneReview_IsTakenOutByTheNightlyRun()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var studied = await StudyAsync(client);
        await RunAsync();

        // Undoing writes no event, so only the nightly run, which looks at recent rows again, sees it
        (await client.DeleteAsync($"/api/dictionaries/flashcards/sessions/{studied.SessionId}/reviews/{studied.ReviewIds[^1]}", Ct))
            .IsSuccessStatusCode.ShouldBeTrue();
        await RunAsync(nightly: true);

        var row = (await RowsAsync(userId)).ShouldHaveSingleItem();
        row.CardsReviewed.ShouldBe(2);
        row.CardsRemembered.ShouldBe(1);
    }

    [Fact]
    public async Task ADeletedMaterial_TakesItsDaysWithIt()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var studied = await StudyAsync(client);
        await RunAsync();
        (await RowsAsync(userId)).ShouldNotBeEmpty();

        (await client.DeleteAsync($"/api/materials/{studied.MaterialId}", Ct)).IsSuccessStatusCode.ShouldBeTrue();
        // Its events went with it, and a run after that writes nothing back
        await RunAsync(nightly: true);

        (await RowsAsync(userId)).ShouldBeEmpty();
    }
}

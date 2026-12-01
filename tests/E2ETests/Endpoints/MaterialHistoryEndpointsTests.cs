using Domain.Utility.Essay;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Dictionary;
using Application.DTOs.Flashcard;
using Application.DTOs.Material;
using Application.DTOs.MaterialHistory;
using Application.DTOs.Note;
using Application.DTOs.RichTextDocument;
using Application.Essays;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Milestone;
using Domain.Utility.Note;
using Domain.Utility.Review;
using Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// The history API: only for the owner, only with the flag, and the numbers of what was done.
// Every test has its own user, so they can run in parallel on the shared database
public class MaterialHistoryEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public MaterialHistoryEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private static async Task<Guid> CreateMaterialAsync(HttpClient client) =>
        (await ReadAsync<MaterialResponseDto>(await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Norsk A2", Type = MaterialType.course, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct))).Id;

    // One word answered "don't know" twice and "know" once, and two checked essays
    private async Task<Guid> StudyAsync(HttpClient client)
    {
        var materialId = await CreateMaterialAsync(client);
        var dictionary = await ReadAsync<DictionaryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/materials/{materialId}", new DictionaryCreateDto { Title = "Ord" }, JsonOptions, Ct));
        var entry = await ReadAsync<DictionaryEntryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/entries", new DictionaryEntryCreateDto { Term = "hund", Translation = "собака" }, JsonOptions, Ct));
        var session = await ReadAsync<FlashcardSessionResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/flashcards/sessions", new FlashcardSessionCreateDto { Mode = FlashcardSessionMode.All }, JsonOptions, Ct));
        foreach (var rating in new[] { ReviewRating.Again, ReviewRating.Again, ReviewRating.Good })
        {
            await ReadAsync<FlashcardReviewResponseDto>(await client.PostAsJsonAsync(
                $"/api/dictionaries/flashcards/sessions/{session.Id}/reviews",
                new FlashcardReviewCreateDto { Id = Guid.NewGuid(), EntryId = entry.Id, Rating = rating }, JsonOptions, Ct));
        }

        await AddCheckedEssayAsync(client, materialId, "Jeg bor i Oslo og jeg liker Oslo.", score: 55, errors: 3);
        await AddCheckedEssayAsync(client, materialId, "I dag skriver jeg mye bedre enn før, med flere nye ord.", score: 74, errors: 1);

        return materialId;
    }

    // An essay with a check stored as the AI check stores it, so no AI is called
    private async Task AddCheckedEssayAsync(HttpClient client, Guid materialId, string text, int score, int errors)
    {
        // An essay note as it was stored before the essays section; new ones can't be made through the API
        var userId = Guid.Parse(client.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).First());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = new Domain.Entities.Note
        {
            Id = Guid.NewGuid(), UserId = userId, MaterialId = materialId, Title = "Essay", Type = NoteType.essay,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Notes.Add(stored);
        stored.TextContent = JsonSerializer.SerializeToDocument(new RichTextDocument
        {
            Content = [new Node { Type = "paragraph", Content = [new Node { Type = "text", Text = text }] }],
        });
        stored.EssayReview = EssayRules.ToDocument(new EssayReview
        {
            Score = score,
            Criteria = [],
            Strengths = [],
            Improvements = [],
            Corrections = Enumerable.Range(0, errors)
                .Select(i => new EssayCorrection($"o{i}", $"c{i}", "why", EssayCorrectionCategory.Grammar))
                .ToList(),
            WordCount = EssayRules.CountWords(text),
            Language = "uk",
            IsTextTruncated = false,
            CheckedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Owner_SeesTheirHistory()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var materialId = await StudyAsync(client);

        // Asking for milestones after a session awards what was just reached
        var milestones = await ReadAsync<MaterialMilestonesDto>(await client.GetAsync($"/api/materials/{materialId}/milestones", Ct));
        milestones.Milestones.Select(x => x.Type).ShouldContain(MilestoneType.FirstSession);
        milestones.Milestones.ShouldAllBe(x => !x.IsBackfilled);
        milestones.Wreath.Leaves.ShouldBe(milestones.Milestones.Count);

        var history = await ReadAsync<MaterialHistoryDto>(await client.GetAsync($"/api/materials/{materialId}/history", Ct));

        history.Summary.CardsReviewed.ShouldBe(3);
        history.Summary.CardsRemembered.ShouldBe(1);
        history.Summary.WordsAdded.ShouldBe(1);
        history.Summary.EssaysChecked.ShouldBe(0); // checks were written straight to the notes, not through the check
        history.Summary.ActiveDays.ShouldBe(1);
        history.Summary.CurrentStreakDays.ShouldBe(1);
        history.Days.ShouldHaveSingleItem().Date.ShouldBe(history.Today);
        history.IsPartial.ShouldBeFalse();

        var hard = history.HardestWords.ShouldHaveSingleItem();
        (hard.Term, hard.Misses, hard.Answers).ShouldBe(("hund", 2, 3));

        history.Essays.First.ShouldNotBeNull();
        history.Essays.Latest.ShouldNotBeNull();
        (history.Essays.First.Score, history.Essays.First.Errors, history.Essays.First.UniqueWords).ShouldBe((55, 3, 6));
        (history.Essays.Latest.Score, history.Essays.Latest.Errors).ShouldBe((74, 1));
        history.Essays.Latest.WordCount.ShouldBeGreaterThan(history.Essays.First.WordCount);

        history.Timeline.Count.ShouldBe(milestones.Milestones.Count);
        history.Wreath.Leaves.ShouldBe(milestones.Wreath.Leaves);
    }

    [Fact]
    public async Task MilestonesSince_OnlyTheNewOnes()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var materialId = await StudyAsync(client);
        (await ReadAsync<MaterialMilestonesDto>(await client.GetAsync($"/api/materials/{materialId}/milestones", Ct)))
            .Milestones.ShouldNotBeEmpty();

        var since = Uri.EscapeDataString(DateTime.UtcNow.ToString("O"));
        var again = await ReadAsync<MaterialMilestonesDto>(await client.GetAsync($"/api/materials/{materialId}/milestones?since={since}", Ct));

        again.Milestones.ShouldBeEmpty();
        again.Wreath.Leaves.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task SomeoneElsesMaterial_IsNotFound()
    {
        var owner = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var materialId = await CreateMaterialAsync(owner);
        var stranger = _factory.CreateAuthenticatedClient(Guid.NewGuid());

        (await stranger.GetAsync($"/api/materials/{materialId}/history", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await stranger.GetAsync($"/api/materials/{materialId}/milestones", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await stranger.GetAsync($"/api/materials/{Guid.NewGuid()}/history", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ABackwardRange_IsABadRequest()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var materialId = await CreateMaterialAsync(client);

        (await client.GetAsync($"/api/materials/{materialId}/history?from=2026-11-10&to=2026-11-01", Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task FlagOff_HidesTheFeature_ExceptForPreviewUsers()
    {
        var preview = Guid.NewGuid();
        var off = _factory.WithWebHostBuilder(builder => builder
            .UseSetting("MaterialHistory:Enabled", "false")
            .UseSetting("MaterialHistory:CardsEnabled", "false")
            .UseSetting("MaterialHistory:PreviewUserIds:0", preview.ToString()));

        HttpClient Client(Guid userId)
        {
            var client = off.CreateClient();
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId.ToString());
            return client;
        }

        var user = Client(Guid.NewGuid());
        var materialId = await CreateMaterialAsync(user);
        (await user.GetAsync($"/api/materials/{materialId}/history", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ReadAsync<FeaturesDto>(await user.GetAsync("/api/features", Ct))).MaterialHistory.ShouldBeFalse();

        var tester = Client(preview);
        var ownMaterial = await CreateMaterialAsync(tester);
        (await tester.GetAsync($"/api/materials/{ownMaterial}/history", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var features = await ReadAsync<FeaturesDto>(await tester.GetAsync("/api/features", Ct));
        features.MaterialHistory.ShouldBeTrue();
        features.ShareCards.ShouldBeTrue();
    }
}

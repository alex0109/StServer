using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Dictionary;
using Application.DTOs.Flashcard;
using Application.DTOs.Material;
using Application.DTOs.MaterialHistory;
using Application.DTOs.Profile;
using Application.DTOs.ShareCard;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Review;
using Domain.Utility.Share;
using Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Share cards: only of one's own materials, only what was turned on, nothing about the person, gone when revoked.
// Every test has its own users, so they can run in parallel on the shared database
public class ShareCardEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ShareCardEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    // A material with one word answered once, so it has a history and a first milestone
    private static async Task<Guid> StudiedMaterialAsync(HttpClient client, string title = "Norsk B1")
    {
        var material = await ReadAsync<MaterialResponseDto>(await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = title, Type = MaterialType.course, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct));
        var dictionary = await ReadAsync<DictionaryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/materials/{material.Id}", new DictionaryCreateDto { Title = "Ord" }, JsonOptions, Ct));
        var entry = await ReadAsync<DictionaryEntryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/entries", new DictionaryEntryCreateDto { Term = "hund", Translation = "собака" }, JsonOptions, Ct));
        var session = await ReadAsync<FlashcardSessionResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/flashcards/sessions", new FlashcardSessionCreateDto { Mode = FlashcardSessionMode.All }, JsonOptions, Ct));
        await ReadAsync<FlashcardReviewResponseDto>(await client.PostAsJsonAsync($"/api/dictionaries/flashcards/sessions/{session.Id}/reviews",
            new FlashcardReviewCreateDto { Id = Guid.NewGuid(), EntryId = entry.Id, Rating = ReviewRating.Good }, JsonOptions, Ct));

        return material.Id;
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, ShareCardCreateDto dto) =>
        client.PostAsJsonAsync("/api/cards", dto, JsonOptions, Ct);

    [Fact]
    public async Task Card_ShowsOnlyWhatWasTurnedOn_AndNothingAboutThePerson()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var materialId = await StudiedMaterialAsync(client, "Secret title");
        // A nickname exists, but the author didn't choose to show it
        (await client.PatchAsJsonAsync("/api/profile", new ProfileUpdateDto { Nickname = "Olena" }, JsonOptions, Ct)).IsSuccessStatusCode.ShouldBeTrue();

        var card = await ReadAsync<ShareCardDto>(await CreateAsync(client, new ShareCardCreateDto
        {
            Template = ShareCardTemplate.ThenVsNow,
            MaterialIds = [materialId],
            VisibleMetrics = [HistoryMetric.Answers, HistoryMetric.Wreath],
        }));

        var anonymous = _factory.CreateClientWithoutAuth();
        var response = await anonymous.GetAsync($"/api/cards/public/{card.Slug}", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync(Ct);

        json.ShouldNotContain(userId.ToString());
        json.ShouldNotContain(materialId.ToString());
        json.ShouldNotContain("Secret title");
        json.ShouldNotContain("Olena");
        json.ShouldNotContain("\"userId\"", Case.Insensitive);
        json.ShouldContain("\"answers\"", Case.Insensitive);
        json.ShouldContain("\"wreath\"", Case.Insensitive);
        json.ShouldNotContain("\"timeSpent\"", Case.Insensitive);

        var publicCard = JsonDocument.Parse(json).RootElement;
        var code = publicCard.GetProperty("snapshot").GetProperty("referralCode").GetString();
        code.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task ShowingTheName_PutsTheNicknameOnTheCard()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var materialId = await StudiedMaterialAsync(client);
        (await client.PatchAsJsonAsync("/api/profile", new ProfileUpdateDto { Nickname = "Mykola" }, JsonOptions, Ct)).IsSuccessStatusCode.ShouldBeTrue();

        var card = await ReadAsync<ShareCardDto>(await CreateAsync(client, new ShareCardCreateDto
        {
            Template = ShareCardTemplate.ThenVsNow, MaterialIds = [materialId], VisibleMetrics = [HistoryMetric.MaterialTitle], ShowDisplayName = true,
        }));

        var json = await (await _factory.CreateClientWithoutAuth().GetAsync($"/api/cards/public/{card.Slug}", Ct)).Content.ReadAsStringAsync(Ct);
        json.ShouldContain("Mykola");
        json.ShouldContain("Norsk B1");
    }

    [Fact]
    public async Task SomeoneElsesMaterial_CannotBeOnACard()
    {
        var owner = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var foreign = await StudiedMaterialAsync(owner);
        var thief = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var own = await StudiedMaterialAsync(thief);

        (await CreateAsync(thief, new ShareCardCreateDto { Template = ShareCardTemplate.ThenVsNow, MaterialIds = [foreign] }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        // Not even mixed with one of their own
        (await CreateAsync(thief, new ShareCardCreateDto { Template = ShareCardTemplate.ThenVsNow, MaterialIds = [own, foreign] }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task MilestoneCard_TakesOnlyAMilestoneOfThatMaterial()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var materialId = await StudiedMaterialAsync(client);
        var milestones = await ReadAsync<MaterialMilestonesDto>(await client.GetAsync($"/api/materials/{materialId}/milestones", Ct));
        var first = milestones.Milestones.First();

        (await CreateAsync(client, new ShareCardCreateDto { Template = ShareCardTemplate.Milestone, MaterialIds = [materialId] }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CreateAsync(client, new ShareCardCreateDto { Template = ShareCardTemplate.Milestone, MaterialIds = [materialId], MilestoneId = Guid.NewGuid() }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var card = await ReadAsync<ShareCardDto>(await CreateAsync(client, new ShareCardCreateDto
        {
            Template = ShareCardTemplate.Milestone, MaterialIds = [materialId], MilestoneId = first.Id,
        }));
        card.Snapshot.RootElement.GetProperty("milestone").GetProperty("type").GetString().ShouldBe(first.Type.ToString());
    }

    [Fact]
    public async Task RevokedCard_IsGone_ForEveryone()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var materialId = await StudiedMaterialAsync(client);
        var card = await ReadAsync<ShareCardDto>(await CreateAsync(client, new ShareCardCreateDto
        {
            Template = ShareCardTemplate.ThenVsNow, MaterialIds = [materialId], VisibleMetrics = [HistoryMetric.Wreath],
        }));
        var anonymous = _factory.CreateClientWithoutAuth();
        (await anonymous.GetAsync($"/api/cards/public/{card.Slug}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Someone else can't revoke it
        (await _factory.CreateAuthenticatedClient(Guid.NewGuid()).DeleteAsync($"/api/cards/{card.Id}", Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await client.DeleteAsync($"/api/cards/{card.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.DeleteAsync($"/api/cards/{card.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await anonymous.GetAsync($"/api/cards/public/{card.Slug}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var list = await ReadAsync<List<ShareCardDto>>(await client.GetAsync("/api/cards", Ct));
        list.Single(x => x.Id == card.Id).RevokedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Preview_BuildsTheSnapshot_AndSavesNothing()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var materialId = await StudiedMaterialAsync(client);
        var dto = new ShareCardCreateDto
        {
            Template = ShareCardTemplate.ThenVsNow, MaterialIds = [materialId], VisibleMetrics = [HistoryMetric.MaterialTitle, HistoryMetric.Answers],
        };

        var preview = await ReadAsync<JsonElement>(await client.PostAsJsonAsync("/api/cards/preview", dto, JsonOptions, Ct));

        preview.GetProperty("materials")[0].GetProperty("title").GetString().ShouldBe("Norsk B1");
        preview.GetProperty("referralCode").GetString().ShouldBe("PREVIEW0");
        (await ReadAsync<List<ShareCardDto>>(await client.GetAsync("/api/cards", Ct))).ShouldBeEmpty();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Looking at a preview doesn't make a referral code either
            (await db.UserProfiles.Where(x => x.UserId == userId).Select(x => x.ReferralCode).FirstOrDefaultAsync(Ct)).ShouldBeNull();
        }

        (await _factory.CreateAuthenticatedClient(Guid.NewGuid()).PostAsJsonAsync("/api/cards/preview", dto, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task MonthRecap_CountsThisMonth_AndRefusesTheFuture()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var materialId = await StudiedMaterialAsync(client);
        var thisMonth = DateTime.UtcNow.ToString("yyyy-MM");

        var card = await ReadAsync<ShareCardDto>(await CreateAsync(client, new ShareCardCreateDto
        {
            Template = ShareCardTemplate.MonthlyRecap,
            MaterialIds = [materialId],
            Period = thisMonth,
            VisibleMetrics = [HistoryMetric.Answers, HistoryMetric.WordsAdded, HistoryMetric.MostReviewedWord],
        }));

        var recap = card.Snapshot.RootElement.GetProperty("recap");
        recap.GetProperty("kind").GetString().ShouldBe("Month");
        recap.GetProperty("period").GetString().ShouldBe(thisMonth);
        var metrics = recap.GetProperty("metrics").EnumerateArray()
            .ToDictionary(x => x.GetProperty("key").GetString()!, x => x.GetProperty("now").GetProperty("value").GetDouble());
        metrics["Answers"].ShouldBe(1);
        metrics["WordsAdded"].ShouldBe(1);
        recap.GetProperty("mostReviewedWord").GetProperty("term").GetString().ShouldBe("hund");
        // Titles were not turned on
        card.Snapshot.RootElement.GetProperty("materials").GetArrayLength().ShouldBe(0);

        var nextYear = (DateTime.UtcNow.Year + 1).ToString();
        (await CreateAsync(client, new ShareCardCreateDto { Template = ShareCardTemplate.YearRecap, MaterialIds = [materialId], Period = nextYear }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CreateAsync(client, new ShareCardCreateDto { Template = ShareCardTemplate.MonthlyRecap, MaterialIds = [materialId], Period = "2026-13" }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CreateAsync(_factory.CreateAuthenticatedClient(Guid.NewGuid()), new ShareCardCreateDto
        {
            Template = ShareCardTemplate.MonthlyRecap, MaterialIds = [materialId], Period = thisMonth,
        })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UnknownSlug_IsNotFound()
    {
        var anonymous = _factory.CreateClientWithoutAuth();

        (await anonymous.GetAsync("/api/cards/public/AAAAAAAAAAAAAAAAAAAAAAAA", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await anonymous.GetAsync("/api/cards/public/short", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ANewAccountByTheLink_IsCountedForItsAuthor()
    {
        var authorId = Guid.NewGuid();
        var author = _factory.CreateAuthenticatedClient(authorId);
        var materialId = await StudiedMaterialAsync(author);
        var card = await ReadAsync<ShareCardDto>(await CreateAsync(author, new ShareCardCreateDto
        {
            Template = ShareCardTemplate.ThenVsNow, MaterialIds = [materialId], VisibleMetrics = [HistoryMetric.Wreath],
        }));
        var code = card.Snapshot.RootElement.GetProperty("referralCode").GetString()!;

        // A new person opens the app for the first time with the code from the link
        var newcomerId = Guid.NewGuid();
        (await _factory.CreateAuthenticatedClient(newcomerId)
                .PatchAsJsonAsync("/api/profile", new ProfileUpdateDto { TimeZone = "Europe/Oslo", ReferralCode = code }, JsonOptions, Ct))
            .IsSuccessStatusCode.ShouldBeTrue();
        // The author with their own code, and someone who already had a profile, are not counted
        (await author.PatchAsJsonAsync("/api/profile", new ProfileUpdateDto { ReferralCode = code }, JsonOptions, Ct)).IsSuccessStatusCode.ShouldBeTrue();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.UserProfiles.SingleAsync(x => x.UserId == newcomerId, Ct)).ReferredByUserId.ShouldBe(authorId);
        (await db.UserProfiles.SingleAsync(x => x.UserId == authorId, Ct)).ReferredByUserId.ShouldBeNull();

        var stats = await ReadAsync<Application.DTOs.Admin.AdminReferralStatsDto>(await _factory.CreateAdminClient().GetAsync("/api/admin/stats/referrals", Ct));
        stats.SignUps.ShouldBeGreaterThanOrEqualTo(1);
        stats.TopReferrers.ShouldContain(x => x.UserId == authorId && x.SignUps == 1);
    }

    [Fact]
    public async Task CardsOff_CannotBeMade()
    {
        var off = _factory.WithWebHostBuilder(builder => builder.UseSetting("MaterialHistory:CardsEnabled", "false"));
        var client = off.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, Guid.NewGuid().ToString());
        var materialId = await StudiedMaterialAsync(client);

        (await CreateAsync(client, new ShareCardCreateDto { Template = ShareCardTemplate.ThenVsNow, MaterialIds = [materialId] }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}


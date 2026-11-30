using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai;
using Application.DTOs.Essay;
using Application.DTOs.ShareCard;
using Application.Interfaces;
using Application.Jobs;
using Application.Podcasts;
using Domain.Utility.Ai;
using Domain.Utility.Essay;
using Domain.Utility.Share;
using Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// The corrected text read aloud, essay statistics and the essay progress card
public class EssayProgressTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Story =
        "Ich bin gestern in die Stadt gegangen. Dort ich habe einen Freund getroffen und wir haben Kaffee getrunken. " +
        "Wir haben lange gesprochen und viel gelacht. Am Abend bin ich müde nach Hause gefahren und habe ein Buch gelesen. " +
        "Das war ein schöner Tag für mich und meinen Freund.";

    private readonly ApiFactory _factory;
    private readonly WebApplicationFactory<Program> _host;

    public EssayProgressTests(ApiFactory factory)
    {
        _factory = factory;
        _host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Essays:Enabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAiProvider>();
                services.AddSingleton<IAiProvider, FakeProvider>();
                services.RemoveAll<ISpeechSynthesizer>();
                services.AddSingleton<ISpeechSynthesizer, FakeSpeech>();
                services.RemoveAll<IAudioStorage>();
                services.AddSingleton<IAudioStorage, FakeStorage>();
            });
        });
    }

    private HttpClient Client(Guid userId, WebApplicationFactory<Program>? host = null)
    {
        var client = (host ?? _host).CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId.ToString());
        return client;
    }

    private async Task<(EssayDto Essay, EssayReviewDto Review)> ReviewedAsync(HttpClient client)
    {
        var essay = await (await client.PostAsJsonAsync("/api/essays",
            new EssayCreateDto { Title = "Mein Tag", Language = "de" }, JsonOptions, Ct)).Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct);
        (await client.PutAsJsonAsync($"/api/essays/{essay!.Id}/drafts/{essay.Draft.Id}",
            new EssayDraftSaveDto { Text = Story, Version = 1 }, JsonOptions, Ct)).EnsureSuccessStatusCode();
        var pending = await (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/review", null, Ct))
            .Content.ReadFromJsonAsync<EssayReviewDto>(JsonOptions, Ct);
        await using (var scope = _host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<EssayReviewJob>().Run(pending!.Id);
        return (essay, (await client.GetFromJsonAsync<EssayReviewDto>($"/api/essays/{essay.Id}/reviews/{pending!.Id}", JsonOptions, Ct))!);
    }

    private async Task<List<AiUsageStatus>> ReadAloudUsageAsync(Guid userId)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AiUsages.Where(x => x.UserId == userId && x.Feature == AiFeature.EssayReadAloud).Select(x => x.Status).ToListAsync(Ct);
    }

    [Fact]
    public async Task ReadAloud_VoicesTheCorrectedOwnText_Once_AndGoesWithTheEssay()
    {
        var userId = Guid.NewGuid();
        var client = Client(userId);
        var (essay, review) = await ReviewedAsync(client);

        var started = await (await client.PostAsync($"/api/essays/{essay.Id}/reviews/{review.Id}/audio", null, Ct))
            .Content.ReadFromJsonAsync<EssayAudioDto>(JsonOptions, Ct);
        started!.Status.ShouldBe(EssayAudioStatus.Generating);

        await using (var scope = _host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<EssayAudioJob>().Run(review.Id);

        var ready = await client.GetFromJsonAsync<EssayAudioDto>($"/api/essays/{essay.Id}/reviews/{review.Id}/audio", JsonOptions, Ct);
        ready!.Status.ShouldBe(EssayAudioStatus.Ready);
        ready.Url.ShouldStartWith($"https://audio.test/essays/{userId}/{review.Id}.mp3");

        // The learner's own text with the marked fix, never anything else
        var spoken = string.Join(" ", FakeSpeech.Spoken);
        spoken.ShouldContain("Dort habe ich einen Freund");
        spoken.ShouldNotContain("Dort ich habe");
        spoken.ShouldContain("Am Abend bin ich müde");

        // Asked again: the same recording, not paid again
        (await (await client.PostAsync($"/api/essays/{essay.Id}/reviews/{review.Id}/audio", null, Ct))
            .Content.ReadFromJsonAsync<EssayAudioDto>(JsonOptions, Ct))!.Status.ShouldBe(EssayAudioStatus.Ready);
        (await ReadAloudUsageAsync(userId)).ShouldBe([AiUsageStatus.Succeeded]);

        (await client.DeleteAsync($"/api/essays/{essay.Id}", Ct)).EnsureSuccessStatusCode();
        FakeStorage.Files.ContainsKey($"essays/{userId}/{review.Id}.mp3").ShouldBeFalse();
    }

    [Fact]
    public async Task ReadAloud_WithoutTheSpeechService_IsUnavailable_AndCostsNothing()
    {
        // The shared test host has no speech keys, like a server without Azure
        var host = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Essays:Enabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAiProvider>();
                services.AddSingleton<IAiProvider, FakeProvider>();
            });
        });
        var userId = Guid.NewGuid();
        var client = Client(userId, host);
        var (essay, review) = await ReviewedAsync(Client(userId));

        (await client.PostAsync($"/api/essays/{essay.Id}/reviews/{review.Id}/audio", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await ReadAloudUsageAsync(userId)).ShouldBeEmpty();
        (await Client(Guid.NewGuid()).PostAsync($"/api/essays/{essay.Id}/reviews/{review.Id}/audio", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Stats_ShowScoresPerCriterionOverTime_AndTheTopMistakes()
    {
        var client = Client(Guid.NewGuid());
        await ReviewedAsync(client);
        await ReviewedAsync(client);

        var stats = await client.GetFromJsonAsync<EssayStatsDto>("/api/essays/stats?language=de", JsonOptions, Ct);

        stats!.Essays.ShouldBe(2);
        stats.ReviewedEssays.ShouldBe(2);
        stats.Languages.ShouldBe([new EssayLanguageCountDto("de", 2)]);
        stats.Points.Count.ShouldBe(2);
        stats.Points[0].Criteria.Keys.OrderBy(x => x).ShouldBe(["Coherence", "Grammar", "TaskResponse", "Vocabulary"]);
        stats.Points[0].Score.ShouldBe(71);
        var top = stats.TopMistakes.First();
        top.Total.ShouldBe(2);
        top.Last30Days.ShouldBe(2);

        (await client.GetFromJsonAsync<EssayStatsDto>("/api/essays/stats?language=nb", JsonOptions, Ct))!.Points.ShouldBeEmpty();
        (await client.GetAsync("/api/essays/stats?language=xx", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ProgressCard_ShowsScoresOnly()
    {
        var userId = Guid.NewGuid();
        var client = Client(userId);
        var (essay, _) = await ReviewedAsync(client);

        var created = await client.PostAsJsonAsync("/api/cards",
            new ShareCardCreateDto { Template = ShareCardTemplate.EssayProgress, EssayId = essay.Id }, JsonOptions, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var card = await created.Content.ReadFromJsonAsync<ShareCardDto>(JsonOptions, Ct);

        var anonymous = _factory.CreateClientWithoutAuth();
        var publicCard = await anonymous.GetStringAsync($"/api/cards/public/{card!.Slug}", Ct);
        publicCard.ShouldContain("\"latestScore\":{\"value\":71");
        publicCard.ShouldNotContain("Mein Tag");
        publicCard.ShouldNotContain("Freund");
        publicCard.ShouldNotContain(userId.ToString());

        // Someone else's essay is not found; an essay without a review has nothing to show
        (await Client(Guid.NewGuid()).PostAsJsonAsync("/api/cards",
            new ShareCardCreateDto { Template = ShareCardTemplate.EssayProgress, EssayId = essay.Id }, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var empty = await (await client.PostAsJsonAsync("/api/essays",
            new EssayCreateDto { Title = "Leer", Language = "de" }, JsonOptions, Ct)).Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct);
        (await client.PostAsJsonAsync("/api/cards",
            new ShareCardCreateDto { Template = ShareCardTemplate.EssayProgress, EssayId = empty!.Id }, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/cards",
            new ShareCardCreateDto { Template = ShareCardTemplate.EssayProgress }, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private sealed class FakeProvider : IAiProvider
    {
        public string Name => "Anthropic";
        public bool IsConfigured => true;

        public Task<AiCompletion> CompleteAsync(AiRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AiCompletion
            {
                Text = """
                    {"taskResponse":{"score":70,"comment":"Ok."},"coherence":{"score":80,"comment":"Ok."},
                     "vocabulary":{"score":60,"comment":"Ok."},"grammar":{"score":75,"comment":"Ok."},
                     "strengths":["Klar"],"improvements":["Mehr"],"inExpectedLanguage":true,"isEssay":true,
                     "corrections":[{"original":"Dort ich habe","contextBefore":"gegangen. ","contextAfter":" einen","correction":"Dort habe ich","explanation":"Verb an zweiter Stelle.","category":"wordOrder","ruleCode":"de.word-order.verb-second","severity":"major"}]}
                    """,
                Provider = Name,
                Model = "fake",
                InputTokens = 100,
                OutputTokens = 50,
            });
    }

    // Silent frames; only this class records with it, its tests run one after another
    private sealed class FakeSpeech : ISpeechSynthesizer
    {
        public static readonly ConcurrentBag<string> Spoken = [];

        public bool IsConfigured => true;

        public Task<byte[]> SynthesizeAsync(string language, IReadOnlyList<PodcastLine> lines, CancellationToken cancellationToken = default)
        {
            Spoken.Add(string.Join(" ", lines.Select(x => x.Text)));
            var frame = new byte[144];
            frame[0] = 0xFF;
            frame[1] = 0xF3;
            frame[2] = 0x64;
            frame[3] = 0xC4;
            return Task.FromResult(Enumerable.Range(0, 10).SelectMany(_ => frame).ToArray());
        }
    }

    private sealed class FakeStorage : IAudioStorage
    {
        public static readonly ConcurrentDictionary<string, byte[]> Files = new();

        public bool IsConfigured => true;

        public Task UploadAsync(string path, byte[] content, string contentType, CancellationToken cancellationToken = default)
        {
            Files[path] = content;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
        {
            Files.TryRemove(path, out _);
            return Task.CompletedTask;
        }

        public Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Uri GetReadUrl(string path, TimeSpan validFor) => new($"https://audio.test/{path}");
    }
}

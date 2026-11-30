using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai;
using Application.DTOs.Dictionary;
using Application.DTOs.Essay;
using Application.DTOs.Material;
using Application.Interfaces;
using Application.Jobs;
using Domain.Utility.Essay;
using Domain.Utility.Material;
using Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Exam mode keeps its clock on the server; the challenge picks words of the essay's material
public class EssayExamTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Letter =
        "Dear Mr Smith, I am writing to ask whether I could change my working hours from next month. " +
        "At the moment I start at eight, but my daughter has started school and I need to take her there every morning. " +
        "I would be grateful if I could start at nine and finish an hour later. Yours sincerely, Anna";

    private readonly ApiFactory _factory;

    public EssayExamTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private WebApplicationFactory<Program> Host(string onExpiry = "Overtime") => _factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("Essays:Enabled", "true");
        builder.UseSetting("Essays:ExamOnExpiry", onExpiry);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAiProvider>();
            services.AddSingleton<IAiProvider, FakeProvider>();
        });
    });

    private static HttpClient Client(WebApplicationFactory<Program> host, Guid userId)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId.ToString());
        return client;
    }

    private static async Task<EssayDto> CreateAsync(HttpClient client, string? format = "Ielts/B2/Letter", Guid? materialId = null)
    {
        var response = await client.PostAsJsonAsync("/api/essays",
            new EssayCreateDto { Title = "Working hours", Language = "en-GB", Format = format, MaterialId = materialId }, JsonOptions, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct))!;
    }

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, EssayDto essay, string text, int version) =>
        client.PutAsJsonAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}", new EssayDraftSaveDto { Text = text, Version = version }, JsonOptions, Ct);

    private static async Task MoveExamEndAsync(WebApplicationFactory<Program> host, Guid draftId, DateTime endsAt)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.EssayDrafts.Where(x => x.Id == draftId).ExecuteUpdateAsync(x => x.SetProperty(d => d.ExamEndsAt, endsAt), Ct);
    }

    [Fact]
    public async Task ExamMode_StartsOnce_WithTheTimeOfTheTask()
    {
        var client = Client(Host(), Guid.NewGuid());
        var essay = await CreateAsync(client);
        essay.TimeLimitMinutes.ShouldBe(20);

        var started = await (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/exam", null, Ct))
            .Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct);
        var draft = started!.Draft;
        (draft.ExamEndsAt!.Value - draft.ExamStartedAt!.Value).ShouldBe(TimeSpan.FromMinutes(20));
        started.ServerTime.ShouldBeInRange(draft.ExamStartedAt.Value, draft.ExamEndsAt.Value);

        // Another tab or a refresh starts nothing new
        var again = await (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/exam", null, Ct))
            .Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct);
        again!.Draft.ExamEndsAt.ShouldBe(draft.ExamEndsAt);

        var general = await CreateAsync(client, format: null);
        (await client.PostAsync($"/api/essays/{general.Id}/drafts/{general.Draft.Id}/exam", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TimeUp_WithLocking_RefusesChanges()
    {
        var host = Host("Lock");
        var client = Client(host, Guid.NewGuid());
        var essay = await CreateAsync(client);
        await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/exam", null, Ct);
        (await SaveAsync(client, essay, "Dear Mr Smith,", 1)).EnsureSuccessStatusCode();

        await MoveExamEndAsync(host, essay.Draft.Id, DateTime.UtcNow.AddMinutes(-2));
        var late = await SaveAsync(client, essay, "Dear Mr Smith, more", 2);

        late.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await late.Content.ReadAsStringAsync(Ct)).ShouldContain("exam_time_up");

        // Within the grace a save still counts
        await MoveExamEndAsync(host, essay.Draft.Id, DateTime.UtcNow.AddSeconds(-5));
        (await SaveAsync(client, essay, "Dear Mr Smith, more", 2)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TimeUp_WithOvertime_KeepsSaving_AndTheReviewSaysSo()
    {
        var host = Host();
        var client = Client(host, Guid.NewGuid());
        var essay = await CreateAsync(client);
        await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/exam", null, Ct);
        await MoveExamEndAsync(host, essay.Draft.Id, DateTime.UtcNow.AddMinutes(-5));

        (await SaveAsync(client, essay, Letter, 1)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var pending = await (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/review", null, Ct))
            .Content.ReadFromJsonAsync<EssayReviewDto>(JsonOptions, Ct);

        pending!.WrittenOvertime.ShouldBeTrue();
    }

    [Fact]
    public async Task Challenge_TakesThreeWordsOfTheMaterial_AndTheReviewConfirmsTheirUse()
    {
        var host = Host();
        var client = Client(host, Guid.NewGuid());
        var material = await (await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "English B2",
            Type = MaterialType.practice,
            Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct)).Content.ReadFromJsonAsync<MaterialResponseDto>(JsonOptions, Ct);
        var dictionary = await (await client.PostAsJsonAsync($"/api/dictionaries/materials/{material!.Id}",
            new DictionaryCreateDto { Title = "Work" }, JsonOptions, Ct)).Content.ReadFromJsonAsync<DictionaryResponseDto>(JsonOptions, Ct);

        async Task AddAsync(string term) =>
            (await client.PostAsJsonAsync($"/api/dictionaries/{dictionary!.Id}/entries",
                new DictionaryEntryCreateDto { Term = term, Translation = term + " (uk)" }, JsonOptions, Ct)).EnsureSuccessStatusCode();

        await AddAsync("grateful");
        await AddAsync("schedule");
        var essay = await CreateAsync(client, format: null, materialId: material.Id);
        // Two words are not enough for the challenge
        essay.ChallengeAvailable.ShouldBeFalse();
        (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/challenge", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        await AddAsync("daughter");
        (await client.GetFromJsonAsync<EssayDto>($"/api/essays/{essay.Id}", JsonOptions, Ct))!.ChallengeAvailable.ShouldBeTrue();

        var taken = await (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/challenge", null, Ct))
            .Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct);
        taken!.Draft.ChallengeWords.Select(x => x.Term).OrderBy(x => x).ShouldBe(["daughter", "grateful", "schedule"]);
        taken.ChallengeAvailable.ShouldBeFalse();
        var again = await (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/challenge", null, Ct))
            .Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct);
        again!.Draft.ChallengeWords.Select(x => x.EntryId).ShouldBe(taken.Draft.ChallengeWords.Select(x => x.EntryId));

        (await SaveAsync(client, essay, Letter, 1)).EnsureSuccessStatusCode();
        var pending = await (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/review", null, Ct))
            .Content.ReadFromJsonAsync<EssayReviewDto>(JsonOptions, Ct);
        await using (var scope = host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<EssayReviewJob>().Run(pending!.Id);

        var review = await client.GetFromJsonAsync<EssayReviewDto>($"/api/essays/{essay.Id}/reviews/{pending!.Id}", JsonOptions, Ct);
        review!.Status.ShouldBe(EssayReviewStatus.Completed);
        // The fake confirms the words the prompt asked about that the letter uses
        review.UsedChallengeWords.OrderBy(x => x).ShouldBe(["daughter", "grateful"]);
        FakeProvider.LastPrompt.ShouldContain("usedWords");
    }

    [Fact]
    public async Task NoChallengeInExamMode()
    {
        var client = Client(Host(), Guid.NewGuid());
        var essay = await CreateAsync(client);
        await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/exam", null, Ct);

        (await client.PostAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}/challenge", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private sealed class FakeProvider : IAiProvider
    {
        public static string LastPrompt = "";

        public string Name => "Anthropic";
        public bool IsConfigured => true;

        public Task<AiCompletion> CompleteAsync(AiRequest request, CancellationToken cancellationToken)
        {
            LastPrompt = request.UserPrompt;
            // Words the letter really uses, out of those the prompt lists
            var used = new[] { "grateful", "daughter", "schedule" }.Where(w => request.UserPrompt.Contains(w) && Letter.Contains(w));
            return Task.FromResult(new AiCompletion
            {
                Text = $$"""
                    {"taskResponse":{"score":70,"band":7,"comment":"Ok."},"coherence":{"score":70,"band":7,"comment":"Ok."},
                     "vocabulary":{"score":60,"band":6,"comment":"Ok."},"grammar":{"score":70,"band":7,"comment":"Ok."},
                     "strengths":["Clear"],"improvements":["More detail"],"inExpectedLanguage":true,"isEssay":true,"corrections":[],
                     "usedWords":[{{string.Join(',', used.Select(w => $"\"{w}\""))}}]}
                    """,
                Provider = Name,
                Model = "fake",
                InputTokens = 100,
                OutputTokens = 50,
            });
        }
    }
}

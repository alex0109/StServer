using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Material;
using Application.DTOs.Onboarding;
using Application.Onboarding;
using Domain.Utility.Material;
using Domain.Utility.Onboarding;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// "Set it up for you". Every test has its own user, so they can run in parallel on the shared database
public class OnboardingEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public OnboardingEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private static Task<OnboardingStateDto> StateAsync(HttpClient client) =>
        client.GetAsync("/api/onboarding", Ct).ContinueWith(x => ReadAsync<OnboardingStateDto>(x.Result)).Unwrap();

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, OnboardingAnswersDto answers) =>
        client.PutAsJsonAsync("/api/onboarding", answers, JsonOptions, Ct);

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // A library material in one language and level, with a dictionary of one word
    private async Task<Guid> PublishAsync(string language, string? level, string? exam = null)
    {
        var title = $"Lib {Guid.NewGuid():N}"[..20];
        var body = $$$"""
            {"authorNickname":"Studytracker","language":"{{{language}}}","level":{{{(level is null ? "null" : $"\"{level}\"")}}},
             "examFormat":{{{(exam is null ? "null" : $"\"{exam}\"")}}},
             "snapshot":{"title":"{{{title}}}","type":"course","link":null,
             "content":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hei"}]}]},
             "notes":[],"questions":[],
             "dictionaries":[{"title":"Ord","description":null,"entries":[
               {"key":1,"term":"hund","translation":"собака","transcription":null,"partOfSpeech":null,"grammarInfo":null,"example":null,"exampleTranslation":null,"note":null,"synonyms":[],"position":0}]}]}}
            """;
        var response = await _factory.CreateAdminClient().PostAsync("/api/admin/library/items/import",
            new StringContent(body, Encoding.UTF8, "application/json"), Ct);
        return (await ReadAsync<JsonElement>(response)).GetProperty("item").GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task ANewUser_GetsTheFlow_SomeoneWithMaterials_OnlyACard()
    {
        var fresh = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var state = await StateAsync(fresh);
        state.Enabled.ShouldBeTrue();
        state.ShowFlow.ShouldBeTrue();
        state.ShowCard.ShouldBeFalse();

        var existing = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        await ReadAsync<MaterialCreateResponseDto>(await existing.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Mine", Type = MaterialType.article, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct));
        var theirs = await StateAsync(existing);
        theirs.ShowFlow.ShouldBeFalse();
        theirs.ShowCard.ShouldBeTrue();

        // Closed for good
        var dismissed = await ReadAsync<OnboardingStateDto>(await existing.PostAsync("/api/onboarding/dismiss-card", null, Ct));
        dismissed.ShowCard.ShouldBeFalse();
        (await StateAsync(existing)).ShowCard.ShouldBeFalse();
    }

    [Fact]
    public async Task AnInvitation_GoesFirst_AndThenNoFlowIsForced()
    {
        // Someone who came by a library link has the material before they ever see onboarding
        var itemId = await PublishAsync("nb", "A2");
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        (await client.PostAsync($"/api/library/{itemId}/start", null, Ct)).IsSuccessStatusCode.ShouldBeTrue();

        var state = await StateAsync(client);
        state.ShowFlow.ShouldBeFalse();
        state.ShowCard.ShouldBeTrue();

        // Going through it anyway: the recommendations step can be left out
        (await ReadAsync<OnboardingRecommendationsDto>(await client.GetAsync("/api/onboarding/recommendations", Ct)))
            .HasMaterial.ShouldBeTrue();
    }

    [Fact]
    public async Task Answers_AreSaved_AndTheLanguagesGoToTheProfile()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);

        var saved = await ReadAsync<OnboardingStateDto>(await SaveAsync(client, new OnboardingAnswersDto
        {
            Step = 2, Subject = OnboardingSubject.Language, TargetLanguage = "nb", NativeLanguage = "uk", Level = "a2",
            Goal = OnboardingGoal.Exam, ExamFormat = "norskprove", ExamDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3)),
        }));

        saved.Step.ShouldBe(2);
        saved.Level.ShouldBe("A2");
        saved.ExamFormat.ShouldBe("Norskprove");
        var profile = await WithDbAsync(db => db.UserProfiles.AsNoTracking().SingleAsync(x => x.UserId == userId, Ct));
        profile.StudyLanguage.ShouldBe("nb");
        profile.NativeLanguage.ShouldBe("uk");

        // A past exam is refused, an unknown language too
        (await SaveAsync(client, new OnboardingAnswersDto
        {
            Subject = OnboardingSubject.Language, Goal = OnboardingGoal.Exam, ExamDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-3)),
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await SaveAsync(client, new OnboardingAnswersDto { Subject = OnboardingSubject.Language, TargetLanguage = "Klingon" }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TheLibrary_IsRecommendedByLanguageAndLevel_AndSetupRunsOnce()
    {
        // A language nobody else in the shared database uses, so other tests' items don't mix in
        var language = "sv";
        var a2 = await PublishAsync(language, "A2");
        await PublishAsync(language, "C1");
        await PublishAsync("da", "A2");

        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var examDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(2));
        await ReadAsync<OnboardingStateDto>(await SaveAsync(client, new OnboardingAnswersDto
        {
            Step = 3, Subject = OnboardingSubject.Language, TargetLanguage = language, Level = "A2",
            Goal = OnboardingGoal.Exam, ExamDate = examDate,
        }));

        var recommended = await ReadAsync<OnboardingRecommendationsDto>(await client.GetAsync("/api/onboarding/recommendations", Ct));
        recommended.Items.First().Id.ShouldBe(a2);
        recommended.Items.ShouldAllBe(x => x.Language == language);
        recommended.TemplateType.ShouldBe(MaterialType.course);

        var setup = new OnboardingSetupDto { LibraryItemId = a2, RequestId = Guid.NewGuid() };
        var first = await ReadAsync<OnboardingSetupResultDto>(await client.PostAsJsonAsync("/api/onboarding/setup", setup, JsonOptions, Ct));
        var again = await ReadAsync<OnboardingSetupResultDto>(await client.PostAsJsonAsync("/api/onboarding/setup", setup, JsonOptions, Ct));

        first.FromLibrary.ShouldBeTrue();
        first.DeadlineSet.ShouldBeTrue();
        again.MaterialId.ShouldBe(first.MaterialId);
        var materials = await WithDbAsync(db => db.Materials.AsNoTracking().Include(x => x.Dictionaries)
            .Where(x => x.UserId == userId).ToListAsync(Ct));
        materials.Single().Deadline.ShouldBe(examDate);
        // The copy's dictionary is in the library material's language
        materials.Single().Dictionaries.Single().Language.ShouldBe(language);
    }

    [Fact]
    public async Task WithoutAFit_ATemplateMaterialIsMade_Once()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        await ReadAsync<OnboardingStateDto>(await SaveAsync(client, new OnboardingAnswersDto
        {
            Step = 3, Subject = OnboardingSubject.Programming, Goal = OnboardingGoal.Work,
        }));

        var recommended = await ReadAsync<OnboardingRecommendationsDto>(await client.GetAsync("/api/onboarding/recommendations", Ct));
        recommended.Items.ShouldBeEmpty();
        recommended.TemplateType.ShouldBe(MaterialType.practice);

        var setup = new OnboardingSetupDto { MaterialType = MaterialType.practice, Title = "Python", RequestId = Guid.NewGuid() };
        var first = await ReadAsync<OnboardingSetupResultDto>(await client.PostAsJsonAsync("/api/onboarding/setup", setup, JsonOptions, Ct));
        await ReadAsync<OnboardingSetupResultDto>(await client.PostAsJsonAsync("/api/onboarding/setup", setup, JsonOptions, Ct));

        first.FirstScreen.ShouldBe(MaterialFirstScreen.CreateQuestion);
        (await WithDbAsync(db => db.Materials.CountAsync(x => x.UserId == userId, Ct))).ShouldBe(1);

        var done = await ReadAsync<OnboardingStateDto>(await client.PostAsync("/api/onboarding/complete", null, Ct));
        done.CompletedAt.ShouldNotBeNull();
        done.ShowFlow.ShouldBeFalse();
        done.ShowCard.ShouldBeFalse();
    }

    [Fact]
    public async Task Skipping_EndsIt_AndTheStatsAreCountsForTheAdminOnly()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        await ReadAsync<OnboardingStateDto>(await SaveAsync(client, new OnboardingAnswersDto
        {
            Subject = OnboardingSubject.Language, TargetLanguage = "pl", Goal = OnboardingGoal.Personal,
        }));
        var skipped = await ReadAsync<OnboardingStateDto>(await client.PostAsync("/api/onboarding/skip", null, Ct));
        skipped.ShowFlow.ShouldBeFalse();

        (await client.GetAsync("/api/admin/onboarding/stats", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await _factory.CreateAdminClient(secondFactor: false).GetAsync("/api/admin/onboarding/stats", Ct)).IsSuccessStatusCode.ShouldBeFalse();

        var stats = await ReadAsync<OnboardingStatsDto>(await _factory.CreateAdminClient().GetAsync("/api/admin/onboarding/stats", Ct));
        stats.Skipped.ShouldBeGreaterThanOrEqualTo(1);
        stats.ByLanguage.ShouldContain(x => x.Key == "pl");
        stats.BySubject.ShouldContain(x => x.Key == "Language");
    }

    [Fact]
    public async Task WhenOff_NothingShows_ButPreviewUsersSeeIt()
    {
        var preview = Guid.NewGuid();
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<OnboardingOptions>();
            services.AddSingleton(new OnboardingOptions { Enabled = false, PreviewUserIds = [preview] });
        }));
        HttpClient Client(Guid id)
        {
            var client = host.CreateClient();
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
            return client;
        }

        var someone = Client(Guid.NewGuid());
        (await StateAsync(someone)).Enabled.ShouldBeFalse();
        (await SaveAsync(someone, new OnboardingAnswersDto())).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await StateAsync(Client(preview))).ShowFlow.ShouldBeTrue();
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai;
using Application.DTOs.LevelTest;
using Application.Interfaces;
using Application.LevelTest;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// The placement test: open to guests, kept once someone signs in. Every test has its own user
public class LevelTestEndpointsTests : IClassFixture<ApiFactory>
{
    private const string TokenHeader = "X-Level-Test-Token";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private const string WritingAnswer = """
        {"inExpectedLanguage":true,"level":"B2","closerTo":"C1","comment":"Clear and varied.",
         "strengths":["Linking words"],"improvements":["More precise vocabulary","Fewer article slips"]}
        """;

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public LevelTestEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, string language = "en-GB") =>
        client.PostAsJsonAsync("/api/level-test/attempts", new { language }, JsonOptions, Ct);

    private static Task<HttpResponseMessage> AnswerAsync(HttpClient client, Guid attemptId, string? itemId, int choice,
        string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/level-test/attempts/{attemptId}/answers")
        {
            Content = JsonContent.Create(new { itemId, choice }, options: JsonOptions),
        };
        if (token is not null) request.Headers.Add(TokenHeader, token);
        return client.SendAsync(request, Ct);
    }

    private static Task<HttpResponseMessage> SendWithTokenAsync(HttpClient client, HttpMethod method, string url, string? token)
    {
        var request = new HttpRequestMessage(method, url);
        if (token is not null) request.Headers.Add(TokenHeader, token);
        return client.SendAsync(request, Ct);
    }

    // Answers every question with the first option shown until the test ends
    private static async Task<LevelTestStateDto> FinishAsync(HttpClient client, LevelTestStateDto state, string? token = null)
    {
        while (!state.Finished)
        {
            state.Question.ShouldNotBeNull();
            state = await ReadAsync<LevelTestStateDto>(await AnswerAsync(client, state.AttemptId, state.Question.Id, 0, token));
        }
        return state;
    }

    private HttpClient ClientWithFakeAi(Guid userId)
    {
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAiProvider>();
            services.AddSingleton<IAiProvider, FakeProvider>();
        }));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId.ToString());
        return client;
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    [Fact]
    public async Task Languages_AreOpenToGuests()
    {
        var languages = await ReadAsync<List<LevelTestLanguageDto>>(
            await _factory.CreateClientWithoutAuth().GetAsync("/api/level-test/languages", Ct));

        languages.Select(x => x.Language).ShouldBe(["en-GB", "nb"]);
        languages.ShouldAllBe(x => x.Questions >= 150);
    }

    [Fact]
    public async Task AnUnknownLanguage_IsABadRequest()
    {
        var response = await StartAsync(_factory.CreateClientWithoutAuth(), "xx");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AGuest_TakesTheTest_WithItsToken_AndSignsInToKeepIt()
    {
        var guest = _factory.CreateClientWithoutAuth();
        var state = await ReadAsync<LevelTestStateDto>(await StartAsync(guest));

        state.Token.ShouldNotBeNullOrEmpty();
        state.Answered.ShouldBe(0);
        state.Question.ShouldNotBeNull();
        state.Question.Options.Count.ShouldBeInRange(3, 4);
        // Only a hash of the token is kept
        var stored = await WithDbAsync(db => db.LevelTestAttempts.AsNoTracking().SingleAsync(x => x.Id == state.AttemptId, Ct));
        stored.TokenHash.ShouldNotBe(state.Token);
        stored.UserId.ShouldBeNull();

        // Without the token the attempt does not exist
        (await AnswerAsync(guest, state.AttemptId, state.Question.Id, 0)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await SendWithTokenAsync(guest, HttpMethod.Get, $"/api/level-test/attempts/{state.AttemptId}", "wrong"))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var token = state.Token!;
        var finished = await FinishAsync(guest, state, token);

        finished.Result.ShouldNotBeNull();
        finished.Answered.ShouldBeInRange(LevelTestEngine.MinItems, LevelTestEngine.MaxItems);
        LevelScale.Index(finished.Result.Level).ShouldBeGreaterThanOrEqualTo(0);
        finished.Result.Skills.ShouldNotBeEmpty();
        finished.Result.Writing.ShouldBeNull();
        finished.Claimed.ShouldBeFalse();

        // Signing in keeps the result as the user's level
        var userId = Guid.NewGuid();
        var user = _factory.CreateAuthenticatedClient(userId);
        var claimed = await ReadAsync<LevelTestStateDto>(
            await SendWithTokenAsync(user, HttpMethod.Post, $"/api/level-test/attempts/{state.AttemptId}/claim", token));
        claimed.Claimed.ShouldBeTrue();

        var levels = await ReadAsync<List<LanguageLevelDto>>(await user.GetAsync("/api/level-test/levels", Ct));
        var level = levels.ShouldHaveSingleItem();
        level.Language.ShouldBe("en-GB");
        level.Level.ShouldBe(finished.Result.Level);
        level.AttemptId.ShouldBe(state.AttemptId);
        level.Summary.ShouldStartWith(finished.Result.Level);

        // The token opened it once: now it is the user's, not the guest's
        (await SendWithTokenAsync(guest, HttpMethod.Get, $"/api/level-test/attempts/{state.AttemptId}", token))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await SendWithTokenAsync(_factory.CreateAuthenticatedClient(Guid.NewGuid()), HttpMethod.Post,
            $"/api/level-test/attempts/{state.AttemptId}/claim", token)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await user.GetAsync($"/api/level-test/attempts/{state.AttemptId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ClaimingNeedsAnAccount()
    {
        var guest = _factory.CreateClientWithoutAuth();
        var state = await ReadAsync<LevelTestStateDto>(await StartAsync(guest));

        var response = await SendWithTokenAsync(guest, HttpMethod.Post, $"/api/level-test/attempts/{state.AttemptId}/claim", state.Token);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ASignedInUser_GetsNoToken_AndTheLevelIsSavedAtTheEnd()
    {
        var userId = Guid.NewGuid();
        var user = _factory.CreateAuthenticatedClient(userId);

        var state = await ReadAsync<LevelTestStateDto>(await StartAsync(user, "nb"));
        state.Token.ShouldBeNull();
        state.Claimed.ShouldBeTrue();

        var finished = await FinishAsync(user, state);

        var levels = await ReadAsync<List<LanguageLevelDto>>(await user.GetAsync("/api/level-test/levels", Ct));
        levels.ShouldHaveSingleItem().Level.ShouldBe(finished.Result!.Level);
        // Someone else sees nothing
        (await _factory.CreateAuthenticatedClient(Guid.NewGuid()).GetAsync($"/api/level-test/attempts/{state.AttemptId}", Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _factory.CreateClientWithoutAuth().GetAsync($"/api/level-test/attempts/{state.AttemptId}", Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AnAnswerSentTwice_CountsOnce_AndOnlyTheQuestionOnScreenIsAnswered()
    {
        var user = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var state = await ReadAsync<LevelTestStateDto>(await StartAsync(user));
        var first = state.Question!.Id;

        (await AnswerAsync(user, state.AttemptId, first, 9)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await AnswerAsync(user, state.AttemptId, "en-x-00000000", 0)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var once = await ReadAsync<LevelTestStateDto>(await AnswerAsync(user, state.AttemptId, first, 0));
        var twice = await ReadAsync<LevelTestStateDto>(await AnswerAsync(user, state.AttemptId, first, 1));

        once.Answered.ShouldBe(1);
        twice.Answered.ShouldBe(1);
        twice.Question!.Id.ShouldBe(once.Question!.Id);
        once.Question.Id.ShouldNotBe(first);

        // "I don't know" is an answer too
        var dontKnow = await ReadAsync<LevelTestStateDto>(await AnswerAsync(user, state.AttemptId, once.Question.Id, -1));
        dontKnow.Answered.ShouldBe(2);
        var stored = await WithDbAsync(db => db.LevelTestAttempts.AsNoTracking().SingleAsync(x => x.Id == state.AttemptId, Ct));
        stored.Answers.RootElement[1].GetProperty("correct").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task TheWritingPart_IsCheckedOnceTheTestIsDone_AndAddsToTheLevel()
    {
        var userId = Guid.NewGuid();
        var user = ClientWithFakeAi(userId);
        var state = await ReadAsync<LevelTestStateDto>(await StartAsync(user));
        var text = string.Join(' ', Enumerable.Repeat("My town is small but it has a lovely park by the river.", 4));

        // Before the end there is nothing to compare with
        (await user.PostAsJsonAsync($"/api/level-test/attempts/{state.AttemptId}/writing", new { text }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var finished = await FinishAsync(user, state);
        finished.Result!.WritingTask.ShouldNotBeNull();
        finished.Result.WritingTask.MinWords.ShouldBeGreaterThan(0);

        (await user.PostAsJsonAsync($"/api/level-test/attempts/{state.AttemptId}/writing", new { text = "Too short." }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var writing = await ReadAsync<LevelWritingResultDto>(
            await user.PostAsJsonAsync($"/api/level-test/attempts/{state.AttemptId}/writing", new { text }, JsonOptions, Ct));
        writing.Level.ShouldBe("B2");
        writing.CloserTo.ShouldBe("C1");
        writing.Improvements.Count.ShouldBe(2);

        var again = await ReadAsync<LevelTestStateDto>(await user.GetAsync($"/api/level-test/attempts/{state.AttemptId}", Ct));
        again.Result!.Writing!.Level.ShouldBe("B2");
        var level = (await ReadAsync<List<LanguageLevelDto>>(await user.GetAsync("/api/level-test/levels", Ct))).ShouldHaveSingleItem();
        level.WritingLevel.ShouldBe("B2");
        level.Summary.ShouldEndWith("; writing B2");

        // A guest has no AI check, and someone else can't check this test
        (await _factory.CreateClientWithoutAuth().PostAsJsonAsync($"/api/level-test/attempts/{state.AttemptId}/writing", new { text },
            JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ClientWithFakeAi(Guid.NewGuid()).PostAsJsonAsync($"/api/level-test/attempts/{state.AttemptId}/writing", new { text },
            JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ALevel_CanBeRemoved()
    {
        var user = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        await FinishAsync(user, await ReadAsync<LevelTestStateDto>(await StartAsync(user)));

        (await user.DeleteAsync("/api/level-test/levels/en-GB", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await user.DeleteAsync("/api/level-test/levels/en-GB", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ReadAsync<List<LanguageLevelDto>>(await user.GetAsync("/api/level-test/levels", Ct))).ShouldBeEmpty();
    }

    [Fact]
    public async Task DeletingTheAccount_RemovesTestsAndLevels()
    {
        var userId = Guid.NewGuid();
        var user = _factory.CreateAuthenticatedClient(userId);
        await FinishAsync(user, await ReadAsync<LevelTestStateDto>(await StartAsync(user)));

        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IAccountRepository>().DeleteAsync(userId, DateTime.UtcNow);

        (await WithDbAsync(db => db.LevelTestAttempts.CountAsync(x => x.UserId == userId, Ct))).ShouldBe(0);
        (await WithDbAsync(db => db.LanguageLevels.CountAsync(x => x.UserId == userId, Ct))).ShouldBe(0);
    }

    private sealed class FakeProvider : IAiProvider
    {
        public string Name => "Anthropic";
        public bool IsConfigured => true;

        public Task<AiCompletion> CompleteAsync(AiRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AiCompletion { Text = WritingAnswer, Provider = Name, Model = "fake", InputTokens = 400, OutputTokens = 200 });
    }
}

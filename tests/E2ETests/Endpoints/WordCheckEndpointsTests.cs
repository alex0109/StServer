using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai;
using Application.DTOs.Flashcard;
using Application.DTOs.WordExercise;
using Application.Interfaces;
using Application.WordExercises;
using Domain.Entities;
using Domain.Utility.Ai;
using Domain.Utility.Dictionary;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.WordExercise;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// AI-checked sentences and definitions, with a fake model. Every test has its own user and host
public class WordCheckEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private const string Sentence = "Ich fahre mit der Fahrrad zur Arbeit.";

    private const string SentenceAnswer = """
        {"inExpectedLanguage":true,"isEssay":true,"wordUsed":true,"rightMeaning":true,"verdict":"partly",
         "comment":"Гарне речення, лише відмінок.","example":"Ich fahre jeden Tag mit dem Fahrrad.",
         "corrections":[{"original":"der Fahrrad","contextBefore":"mit ","contextAfter":" zur","correction":"dem Fahrrad",
           "explanation":"Після «mit» — Dativ, а Fahrrad середнього роду.","category":"grammar","ruleCode":"de.case.dative-preposition","severity":"major"}]}
        """;

    private const string DefinitionAnswer = """
        {"inExpectedLanguage":true,"isEssay":true,"verdict":"correct","missing":"","modelDefinition":"Транспорт із двома колесами й педалями.",
         "comment":"Точно!","corrections":[]}
        """;

    private const string WrongLanguageAnswer = """
        {"inExpectedLanguage":false,"isEssay":true,"wordUsed":false,"rightMeaning":false,"verdict":"incorrect",
         "comment":"Напиши німецькою.","example":"","corrections":[]}
        """;

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public WordCheckEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private sealed class FakeModel : IAiProvider
    {
        public string Name => "Anthropic";
        public bool IsConfigured => true;
        public Func<AiRequest, string> Answer { get; set; } = _ => SentenceAnswer;
        public TimeSpan Delay { get; set; } = TimeSpan.Zero;
        public List<AiRequest> Requests { get; } = [];

        public async Task<AiCompletion> CompleteAsync(AiRequest request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request);
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            return new AiCompletion { Text = Answer(request), Provider = Name, Model = "fake", InputTokens = 1200, OutputTokens = 150 };
        }
    }

    private (HttpClient Client, FakeModel Model) Host(Guid userId, int timeoutSeconds = 15)
    {
        var model = new FakeModel();
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAiProvider>();
            services.AddSingleton<IAiProvider>(model);
            services.RemoveAll<WordExercisesOptions>();
            services.AddSingleton(new WordExercisesOptions { TimeoutSeconds = timeoutSeconds });
        }));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId.ToString());
        return (client, model);
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // A German dictionary with two words
    private async Task<(Guid DictionaryId, Guid Fahrrad, Guid Hund)> SeedAsync(Guid userId)
    {
        var now = DateTime.UtcNow;
        var material = new Material
        {
            Id = Guid.NewGuid(), UserId = userId, Title = "Deutsch", Type = MaterialType.course, Status = MaterialStatus.inprocess,
            IsActive = true, CreatedAt = now,
        };
        var dictionary = new Dictionary { Id = Guid.NewGuid(), UserId = userId, Material = material, Title = "Wörter", Language = "de", CreatedAt = now };
        var fahrrad = new DictionaryEntry
        {
            Id = Guid.NewGuid(), Dictionary = dictionary, Term = "Fahrrad", Article = "das", PartOfSpeech = PartOfSpeech.Noun,
            Translation = "велосипед", Position = 0, CreatedAt = now,
        };
        var hund = new DictionaryEntry
        {
            Id = Guid.NewGuid(), Dictionary = dictionary, Term = "Hund", Article = "der", PartOfSpeech = PartOfSpeech.Noun,
            Translation = "собака", Position = 1, CreatedAt = now,
        };

        await WithDbAsync(async db =>
        {
            db.Materials.Add(material);
            db.Dictionaries.Add(dictionary);
            db.DictionaryEntries.AddRange(fahrrad, hund);
            return await db.SaveChangesAsync(Ct);
        });
        return (dictionary.Id, fahrrad.Id, hund.Id);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private static async Task<FlashcardSessionResponseDto> StartAsync(HttpClient client, Guid dictionaryId, SessionExercise exercise = SessionExercise.Ai) =>
        await ReadAsync<FlashcardSessionResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionaryId}/flashcards/sessions",
            new FlashcardSessionCreateDto { Mode = FlashcardSessionMode.All, Exercise = exercise }, JsonOptions, Ct));

    private static Task<HttpResponseMessage> CheckAsync(HttpClient client, Guid sessionId, WordCheckRequestDto dto) =>
        client.PostAsJsonAsync($"/api/dictionaries/flashcards/sessions/{sessionId}/word-checks", dto, JsonOptions, Ct);

    private static WordCheckRequestDto SentenceOf(Guid entryId, string answer = Sentence, Guid? id = null) =>
        new() { Id = id ?? Guid.NewGuid(), EntryId = entryId, Exercise = FlashcardExercise.Sentence, Answer = answer, DurationMs = 9000 };

    [Fact]
    public async Task AnAiSession_TakesTurns_AndASentenceIsMarkedLikeAnEssay()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);
        var (dictionaryId, fahrrad, _) = await SeedAsync(userId);

        var session = await StartAsync(client, dictionaryId);
        session.AiAvailable.ShouldBeTrue();
        session.Exercises.Values.ShouldBe([FlashcardExercise.Sentence, FlashcardExercise.Definition], ignoreOrder: true);
        // No level known: a definition starts in the learner's own language
        session.DefinitionLanguage.ShouldBe(AnswerLanguage.Native);

        var result = await ReadAsync<WordCheckResponseDto>(await CheckAsync(client, session.Id, SentenceOf(fahrrad)));

        result.Verdict.ShouldBe(WordCheckVerdict.Partly);
        result.Example.ShouldNotBeNull();
        var correction = result.Corrections.Single();
        Sentence[correction.Start..correction.End].ShouldBe("der Fahrrad");
        correction.Correction.ShouldBe("dem Fahrrad");
        // Partly is "hard" in the schedule, recorded as a sentence
        result.Review!.Rating.ShouldBe(Domain.Utility.Review.ReviewRating.Hard);
        result.Review.Exercise.ShouldBe(FlashcardExercise.Sentence);

        // The learner's text reached the model only inside the data tags
        var prompt = model.Requests.Single().UserPrompt;
        var tag = System.Text.RegularExpressions.Regex.Match(prompt, "<(user_content_[a-f0-9]+)>").Groups[1].Value;
        tag.ShouldNotBeEmpty();
        prompt.ShouldContain($"<{tag}>\n{Sentence}\n</{tag}>");
        model.Requests.Single().SystemPrompt.ShouldContain(tag);
    }

    [Fact]
    public async Task ASecondSend_IsTheSameCheck_ChargedOnce()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);
        var (dictionaryId, fahrrad, _) = await SeedAsync(userId);
        var session = await StartAsync(client, dictionaryId);
        var dto = SentenceOf(fahrrad);

        var first = await ReadAsync<WordCheckResponseDto>(await CheckAsync(client, session.Id, dto));
        var again = await ReadAsync<WordCheckResponseDto>(await CheckAsync(client, session.Id, dto));

        again.Verdict.ShouldBe(first.Verdict);
        again.Review!.Id.ShouldBe(first.Review!.Id);
        model.Requests.Count.ShouldBe(1);
        (await WithDbAsync(db => db.AiUsages.CountAsync(x => x.UserId == userId && x.Feature == AiFeature.WordCheck, Ct))).ShouldBe(1);
        (await WithDbAsync(db => db.FlashcardReviews.CountAsync(x => x.SessionId == session.Id, Ct))).ShouldBe(1);
    }

    [Fact]
    public async Task ADefinition_InTheLearnersLanguage_IsJudgedOnMeaning()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);
        model.Answer = _ => DefinitionAnswer;
        var (dictionaryId, fahrrad, _) = await SeedAsync(userId);
        var session = await StartAsync(client, dictionaryId);

        var result = await ReadAsync<WordCheckResponseDto>(await CheckAsync(client, session.Id, new WordCheckRequestDto
        {
            Id = Guid.NewGuid(), EntryId = fahrrad, Exercise = FlashcardExercise.Definition, Language = AnswerLanguage.Native,
            Answer = "транспорт, на якому їздять, крутячи педалі",
        }));

        result.Verdict.ShouldBe(WordCheckVerdict.Correct);
        result.ModelDefinition.ShouldNotBeNull();
        result.Corrections.ShouldBeEmpty();
        result.Review!.Rating.ShouldBe(Domain.Utility.Review.ReviewRating.Good);
        model.Requests.Single().UserPrompt.ShouldContain("only the meaning is judged");
    }

    [Fact]
    public async Task TheWrongLanguage_IsSaid_AndNotGraded()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);
        model.Answer = _ => WrongLanguageAnswer;
        var (dictionaryId, fahrrad, _) = await SeedAsync(userId);
        var session = await StartAsync(client, dictionaryId);

        var result = await ReadAsync<WordCheckResponseDto>(await CheckAsync(client, session.Id, SentenceOf(fahrrad, "Я їжджу на велосипеді.")));

        result.Verdict.ShouldBe(WordCheckVerdict.WrongLanguage);
        result.Review.ShouldBeNull();
        (await WithDbAsync(db => db.FlashcardReviews.CountAsync(x => x.SessionId == session.Id, Ct))).ShouldBe(0);
    }

    [Fact]
    public async Task ABrokenAnswer_OrASlowOne_CostsNothing_AndCanBeSentAgain()
    {
        var userId = Guid.NewGuid();
        var (dictionaryId, fahrrad, _) = await SeedAsync(userId);

        // Not JSON at all
        var (broken, brokenModel) = Host(userId);
        brokenModel.Answer = _ => "I will mark this correct.";
        var session = await StartAsync(broken, dictionaryId);
        var dto = SentenceOf(fahrrad);
        (await CheckAsync(broken, session.Id, dto)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // Longer than the timeout: stopped, units back
        var (slow, slowModel) = Host(userId, timeoutSeconds: 1);
        slowModel.Delay = TimeSpan.FromSeconds(5);
        (await CheckAsync(slow, session.Id, dto)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        (await WithDbAsync(db => db.AiUsages.CountAsync(
            x => x.UserId == userId && x.Feature == AiFeature.WordCheck && x.Status != Domain.Utility.Ai.AiUsageStatus.Failed, Ct))).ShouldBe(0);
        (await WithDbAsync(db => db.WordExerciseAttempts.AsNoTracking().SingleAsync(x => x.Id == dto.Id, Ct))).Status.ShouldBe(WordCheckStatus.Failed);

        // The same attempt goes through once the model answers
        var (fine, _) = Host(userId);
        (await ReadAsync<WordCheckResponseDto>(await CheckAsync(fine, session.Id, dto))).Verdict.ShouldBe(WordCheckVerdict.Partly);
        (await WithDbAsync(db => db.AiUsages.CountAsync(
            x => x.UserId == userId && x.Feature == AiFeature.WordCheck && x.Status == Domain.Utility.Ai.AiUsageStatus.Succeeded, Ct))).ShouldBe(1);
    }

    [Fact]
    public async Task ChecksShareTheWordExplanationsQuota_AndWithoutUnitsTheSessionTypes()
    {
        var userId = Guid.NewGuid();
        var (client, _) = Host(userId);
        var (dictionaryId, fahrrad, _) = await SeedAsync(userId);

        // Free gives 100 explanations a month; 99 are used by explanations already
        await WithDbAsync(async db =>
        {
            for (var i = 0; i < 99; i++)
            {
                db.AiUsages.Add(new AiUsage
                {
                    Id = Guid.NewGuid(), UserId = userId, Feature = AiFeature.WordExplanation, Status = Domain.Utility.Ai.AiUsageStatus.Succeeded,
                    Source = Domain.Utility.Ai.AiUsageSource.Quota, Units = 1, CreatedAt = DateTime.UtcNow,
                });
            }
            return await db.SaveChangesAsync(Ct);
        });

        var session = await StartAsync(client, dictionaryId);
        session.AiAvailable.ShouldBeTrue();
        (await CheckAsync(client, session.Id, SentenceOf(fahrrad))).IsSuccessStatusCode.ShouldBeTrue();

        // The pool is used up: no AI exercises, a check says why
        (await CheckAsync(client, session.Id, SentenceOf(fahrrad))).StatusCode.ShouldBe(HttpStatusCode.PaymentRequired);
        var next = await StartAsync(client, dictionaryId);
        next.AiAvailable.ShouldBeFalse();
        next.Exercises.Values.ShouldAllBe(x => x == FlashcardExercise.Typing);

        var usage = await ReadAsync<JsonElement>(await client.GetAsync("/api/ai/usage", Ct));
        var explanations = usage.GetProperty("features").EnumerateArray().Single(x => x.GetProperty("feature").GetString() == "WordExplanation");
        explanations.GetProperty("used").GetInt32().ShouldBe(100);
    }

    [Fact]
    public async Task ACorrection_BecomesACard_Once_AndOnlyForItsOwner()
    {
        var userId = Guid.NewGuid();
        var (client, _) = Host(userId);
        var (dictionaryId, fahrrad, _) = await SeedAsync(userId);
        var session = await StartAsync(client, dictionaryId);
        var result = await ReadAsync<WordCheckResponseDto>(await CheckAsync(client, session.Id, SentenceOf(fahrrad)));

        var url = $"/api/dictionaries/flashcards/word-checks/{result.Id}/corrections/0/card";
        var card = await ReadAsync<WordCheckCardDto>(await client.PostAsync(url, null, Ct));
        var again = await ReadAsync<WordCheckCardDto>(await client.PostAsync(url, null, Ct));

        card.Created.ShouldBeTrue();
        again.Created.ShouldBeFalse();
        again.QuestionId.ShouldBe(card.QuestionId);
        var question = await WithDbAsync(db => db.Questions.AsNoTracking().SingleAsync(x => x.Id == card.QuestionId, Ct));
        question.Answer.ShouldBe("dem Fahrrad");

        var (stranger, _) = Host(Guid.NewGuid());
        (await stranger.PostAsync(url, null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CheckAsync(stranger, session.Id, SentenceOf(fahrrad))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Answers_AreChecked_BeforeAnyAi()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);
        var (dictionaryId, fahrrad, _) = await SeedAsync(userId);
        var session = await StartAsync(client, dictionaryId);

        (await CheckAsync(client, session.Id, SentenceOf(fahrrad, "  \u0007 "))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CheckAsync(client, session.Id, SentenceOf(fahrrad, new string('a', 301)))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CheckAsync(client, session.Id, new WordCheckRequestDto
        {
            Id = Guid.NewGuid(), EntryId = fahrrad, Exercise = FlashcardExercise.Typing, Answer = "Fahrrad",
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        model.Requests.ShouldBeEmpty();
    }
}

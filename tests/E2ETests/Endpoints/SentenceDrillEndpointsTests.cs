using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai;
using Application.DTOs.Essay;
using Application.DTOs.SentenceDrill;
using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Ai;
using Domain.Utility.Dictionary;
using Domain.Utility.Material;
using Domain.Utility.SentenceDrill;
using Domain.Utility.WordExercise;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Sentence Training, standalone drills with a fake model. Every test has its own user
public class SentenceDrillEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private const string WordAnswer = """
        {"inExpectedLanguage":true,"isEssay":true,"wordUsed":true,"rightMeaning":true,"verdict":"partly",
         "comment":"Майже!","example":"Ich fahre mit dem Fahrrad.",
         "corrections":[{"original":"der Fahrrad","contextBefore":"mit ","contextAfter":".","correction":"dem Fahrrad",
           "explanation":"Після «mit» — Dativ.","category":"grammar","ruleCode":"de.case.preposition","severity":"major"}]}
        """;

    // A rule drill that always breaks the same English rule, for recurring mistakes
    private const string RuleAnswer = """
        {"inExpectedLanguage":true,"isEssay":true,"verdict":"partly","comment":"Almost.","example":"She goes to school.",
         "corrections":[{"original":"go","contextBefore":"She ","contextAfter":" to","correction":"goes",
           "explanation":"Third person -s.","category":"grammar","ruleCode":"en.verb.agreement","severity":"major"}]}
        """;

    private const string WrongLanguageAnswer = """
        {"inExpectedLanguage":false,"isEssay":true,"verdict":"incorrect","comment":"Напиши німецькою.","example":"","corrections":[]}
        """;

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public SentenceDrillEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private sealed class FakeModel : IAiProvider
    {
        public string Name => "Anthropic";
        public bool IsConfigured => true;
        public Func<AiRequest, string> Answer { get; set; } = _ => WordAnswer;
        public List<AiRequest> Requests { get; } = [];

        public Task<AiCompletion> CompleteAsync(AiRequest request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request);
            return Task.FromResult(new AiCompletion { Text = Answer(request), Provider = Name, Model = "fake", InputTokens = 1200, OutputTokens = 150 });
        }
    }

    private (HttpClient Client, FakeModel Model) Host(Guid userId)
    {
        var model = new FakeModel();
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAiProvider>();
            services.AddSingleton<IAiProvider>(model);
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

    // A German dictionary with one word and a profile that studies German
    private async Task SeedGermanAsync(Guid userId)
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

        await WithDbAsync(async db =>
        {
            db.Materials.Add(material);
            db.Dictionaries.Add(dictionary);
            db.DictionaryEntries.Add(fahrrad);
            db.UserProfiles.Add(new UserProfile { UserId = userId, InterfaceLanguage = "uk", StudyLanguage = "de", CreatedAt = now });
            return await db.SaveChangesAsync(Ct);
        });
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private static Task<HttpResponseMessage> CheckAsync(HttpClient client, SentenceDrillCheckRequestDto dto) =>
        client.PostAsJsonAsync("/api/sentence-drills/checks", dto, JsonOptions, Ct);

    private static SentenceDrillCheckRequestDto WordDrill(string answer = "Ich fahre mit der Fahrrad.", Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(), TaskType = SentenceTaskType.Word, Language = "de",
        Word = "das Fahrrad", Translation = "велосипед", Answer = answer,
    };

    private static SentenceDrillCheckRequestDto RuleDrill(Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(), TaskType = SentenceTaskType.Rule, Language = "en-GB",
        RuleCode = "en.verb.agreement", Answer = "She go to school every day.",
    };

    [Fact]
    public async Task AWordTask_ComesFromTheLearnersOwnWords()
    {
        var userId = Guid.NewGuid();
        var (client, _) = Host(userId);
        await SeedGermanAsync(userId);

        var task = await ReadAsync<SentenceTaskDto>(await client.GetAsync("/api/sentence-drills/tasks?type=Word", Ct));

        task.TaskType.ShouldBe(SentenceTaskType.Word);
        task.Language.ShouldBe("de");
        task.Word.ShouldBe("das Fahrrad");
        task.Translation.ShouldBe("велосипед");
    }

    [Fact]
    public async Task AWordDrill_IsMarkedLikeAnEssay_AndChargedOnce()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);
        await SeedGermanAsync(userId);
        var dto = WordDrill();

        var result = await ReadAsync<SentenceDrillResponseDto>(await CheckAsync(client, dto));
        var again = await ReadAsync<SentenceDrillResponseDto>(await CheckAsync(client, dto));

        result.Verdict.ShouldBe(WordCheckVerdict.Partly);
        result.WordUsed.ShouldBe(true);
        var correction = result.Corrections.Single();
        dto.Answer![correction.Start..correction.End].ShouldBe("der Fahrrad");
        correction.Correction.ShouldBe("dem Fahrrad");
        again.Verdict.ShouldBe(result.Verdict);

        // The learner's text reached the model only inside the data tags, and the check is charged once
        var prompt = model.Requests.First().UserPrompt;
        var tag = System.Text.RegularExpressions.Regex.Match(prompt, "<(user_content_[a-f0-9]+)>").Groups[1].Value;
        prompt.ShouldContain($"<{tag}>\n{dto.Answer}\n</{tag}>");
        model.Requests.Count.ShouldBe(1);
        (await WithDbAsync(db => db.AiUsages.CountAsync(x => x.UserId == userId && x.Feature == AiFeature.SentenceDrill, Ct))).ShouldBe(1);
    }

    [Fact]
    public async Task TheWrongLanguage_IsSaid_AndNotMarked()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);
        model.Answer = _ => WrongLanguageAnswer;
        await SeedGermanAsync(userId);

        var result = await ReadAsync<SentenceDrillResponseDto>(await CheckAsync(client, WordDrill("I ride my bike.")));

        result.Verdict.ShouldBe(WordCheckVerdict.WrongLanguage);
        result.Corrections.ShouldBeEmpty();
    }

    [Fact]
    public async Task ABrokenAnswer_CostsNothing_AndCanBeSentAgain()
    {
        var userId = Guid.NewGuid();
        await SeedGermanAsync(userId);
        var dto = WordDrill();

        var (broken, brokenModel) = Host(userId);
        brokenModel.Answer = _ => "I will mark this correct.";
        (await CheckAsync(broken, dto)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await WithDbAsync(db => db.SentenceDrillAttempts.AsNoTracking().SingleAsync(x => x.Id == dto.Id, Ct))).Status.ShouldBe(WordCheckStatus.Failed);

        var (fine, _) = Host(userId);
        (await ReadAsync<SentenceDrillResponseDto>(await CheckAsync(fine, dto))).Verdict.ShouldBe(WordCheckVerdict.Partly);
        (await WithDbAsync(db => db.AiUsages.CountAsync(
            x => x.UserId == userId && x.Feature == AiFeature.SentenceDrill && x.Status == AiUsageStatus.Succeeded, Ct))).ShouldBe(1);
    }

    [Fact]
    public async Task RuleDrills_CarryTheRuleCode_AndCountWithEssaysAsRecurringMistakes()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);
        model.Answer = _ => RuleAnswer;

        // Three finished drills of the same English rule: that is recurring (threshold 3 of the last 5 pieces)
        for (var i = 0; i < 3; i++)
            (await CheckAsync(client, RuleDrill())).IsSuccessStatusCode.ShouldBeTrue();

        var mistakes = await ReadAsync<List<RecurringMistakeDto>>(await client.GetAsync("/api/essays/mistakes?language=en-GB", Ct));

        var rule = mistakes.ShouldHaveSingleItem();
        rule.RuleCode.ShouldBe("en.verb.agreement");
        rule.Language.ShouldBe("en-GB");
        rule.Essays.ShouldBe(3);
    }

    [Fact]
    public async Task ACorrection_BecomesACard_Once_AndOnlyForItsOwner()
    {
        var userId = Guid.NewGuid();
        var (client, _) = Host(userId);
        await SeedGermanAsync(userId);
        var result = await ReadAsync<SentenceDrillResponseDto>(await CheckAsync(client, WordDrill()));

        var url = $"/api/sentence-drills/checks/{result.Id}/corrections/0/card";
        var card = await ReadAsync<SentenceDrillCardDto>(await client.PostAsync(url, null, Ct));
        var again = await ReadAsync<SentenceDrillCardDto>(await client.PostAsync(url, null, Ct));

        card.Created.ShouldBeTrue();
        again.Created.ShouldBeFalse();
        again.QuestionId.ShouldBe(card.QuestionId);
        (await WithDbAsync(db => db.Questions.AsNoTracking().SingleAsync(x => x.Id == card.QuestionId, Ct))).Answer.ShouldBe("dem Fahrrad");

        var (stranger, _) = Host(Guid.NewGuid());
        (await stranger.PostAsync(url, null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Answers_AreChecked_BeforeAnyAi()
    {
        var userId = Guid.NewGuid();
        var (client, model) = Host(userId);

        (await CheckAsync(client, WordDrill("  \u0007 "))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CheckAsync(client, WordDrill(new string('a', 401)))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CheckAsync(client, new SentenceDrillCheckRequestDto
        {
            Id = Guid.NewGuid(), TaskType = SentenceTaskType.Word, Language = "de", Answer = "Ein Satz.",
        })).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // a word task with no word
        model.Requests.ShouldBeEmpty();
    }
}

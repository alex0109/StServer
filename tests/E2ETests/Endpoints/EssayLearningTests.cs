using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai;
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

// Corrections become words and cards; a rule broken again and again shows up as a recurring mistake
public class EssayLearningTests : IClassFixture<ApiFactory>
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

    private readonly WebApplicationFactory<Program> _host;

    public EssayLearningTests(ApiFactory factory)
    {
        _host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Essays:Enabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAiProvider>();
                services.AddSingleton<IAiProvider, FakeProvider>();
            });
        });
    }

    private HttpClient Client(Guid userId)
    {
        var client = _host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId.ToString());
        return client;
    }

    // An essay with its review written by the job: one word correction ("Stadt") and one word order correction
    private async Task<(EssayDto Essay, EssayReviewDto Review)> ReviewedAsync(HttpClient client, Guid? materialId = null)
    {
        var created = await (await client.PostAsJsonAsync("/api/essays",
            new EssayCreateDto { Title = "Mein Tag", Language = "de", MaterialId = materialId }, JsonOptions, Ct))
            .Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct);
        (await client.PutAsJsonAsync($"/api/essays/{created!.Id}/drafts/{created.Draft.Id}",
            new EssayDraftSaveDto { Text = Story, Version = 1 }, JsonOptions, Ct)).EnsureSuccessStatusCode();

        var pending = await (await client.PostAsync($"/api/essays/{created.Id}/drafts/{created.Draft.Id}/review", null, Ct))
            .Content.ReadFromJsonAsync<EssayReviewDto>(JsonOptions, Ct);
        await using (var scope = _host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<EssayReviewJob>().Run(pending!.Id);

        var review = await client.GetFromJsonAsync<EssayReviewDto>($"/api/essays/{created.Id}/reviews/{pending!.Id}", JsonOptions, Ct);
        review!.Status.ShouldBe(EssayReviewStatus.Completed);
        return (created, review);
    }

    private static Guid Word(EssayReviewDto review) => review.Corrections.Single(x => x.Category == EssayCorrectionCategory.Vocabulary).Id;
    private static Guid Order(EssayReviewDto review) => review.Corrections.Single(x => x.Category == EssayCorrectionCategory.WordOrder).Id;

    [Fact]
    public async Task WordFromAnEssayWithoutMaterial_GoesToTheLanguagesEssaysMaterial_Once()
    {
        var userId = Guid.NewGuid();
        var client = Client(userId);
        var (essay, review) = await ReviewedAsync(client);

        var preview = await client.GetFromJsonAsync<CorrectionDictionaryPreviewDto>($"/api/essays/corrections/{Word(review)}/dictionary", JsonOptions, Ct);
        preview!.Term.ShouldBe("Innenstadt");
        preview.Existing.ShouldBeNull();
        preview.CreatesMaterial.ShouldBeTrue();
        preview.MaterialTitle.ShouldBe("З моїх есе · Німецька");

        var added = await client.PostAsJsonAsync($"/api/essays/corrections/{Word(review)}/dictionary",
            new CorrectionToDictionaryDto { Term = "Innenstadt", Translation = "центр міста" }, JsonOptions, Ct);
        added.StatusCode.ShouldBe(HttpStatusCode.Created);
        var word = await added.Content.ReadFromJsonAsync<CorrectionWordAddedDto>(JsonOptions, Ct);
        word!.MaterialTitle.ShouldBe("З моїх есе · Німецька");

        // The same word is not added twice, from any essay
        var again = await client.PostAsJsonAsync($"/api/essays/corrections/{Word(review)}/dictionary",
            new CorrectionToDictionaryDto { Term = "innenstadt", Translation = "центр" }, JsonOptions, Ct);
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await again.Content.ReadAsStringAsync(Ct)).ShouldContain(word.EntryId.ToString());
        (await client.GetFromJsonAsync<CorrectionDictionaryPreviewDto>($"/api/essays/corrections/{Word(review)}/dictionary", JsonOptions, Ct))!
            .Existing!.EntryId.ShouldBe(word.EntryId);

        // A second essay's words go to the same material
        var (_, second) = await ReviewedAsync(client);
        var card = await (await client.PostAsync($"/api/essays/corrections/{Order(second)}/flashcard", null, Ct))
            .Content.ReadFromJsonAsync<CorrectionCardDto>(JsonOptions, Ct);
        card!.MaterialId.ShouldBe(word.MaterialId);

        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Materials.CountAsync(x => x.UserId == userId && x.AutoEssayLanguage == "de", Ct)).ShouldBe(1);
        (await db.DictionaryEntries.SingleAsync(x => x.Id == word.EntryId, Ct)).SourceCorrectionId.ShouldBe(Word(review));

        // The review now says the word is in the dictionary
        var reloaded = await client.GetFromJsonAsync<EssayReviewDto>($"/api/essays/{essay.Id}/reviews/{review.Id}", JsonOptions, Ct);
        reloaded!.Corrections.Single(x => x.Id == Word(review)).DictionaryEntryId.ShouldBe(word.EntryId);
    }

    [Fact]
    public async Task CardFromACorrection_IsMadeOnce_InTheEssaysMaterial()
    {
        var client = Client(Guid.NewGuid());
        var material = await (await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Deutsch B1",
            Type = MaterialType.practice,
            Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct)).Content.ReadFromJsonAsync<MaterialResponseDto>(JsonOptions, Ct);
        var (essay, review) = await ReviewedAsync(client, material!.Id);

        var first = await client.PostAsync($"/api/essays/corrections/{Order(review)}/flashcard", null, Ct);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var card = await first.Content.ReadFromJsonAsync<CorrectionCardDto>(JsonOptions, Ct);
        card!.MaterialId.ShouldBe(material.Id);

        var second = await client.PostAsync($"/api/essays/corrections/{Order(review)}/flashcard", null, Ct);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<CorrectionCardDto>(JsonOptions, Ct))!.QuestionId.ShouldBe(card.QuestionId);

        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var question = await db.Questions.SingleAsync(x => x.Id == card.QuestionId, Ct);
            question.Title.ShouldBe("Виправ помилку: «Dort ich habe»");
            question.Answer.ShouldBe("Dort habe ich");
            question.Explanation.ShouldBe("Verb an zweiter Stelle.");
        }

        // The word goes to the material's dictionary, made now
        var word = await (await client.PostAsJsonAsync($"/api/essays/corrections/{Word(review)}/dictionary",
            new CorrectionToDictionaryDto { Term = "Innenstadt", Translation = "центр міста" }, JsonOptions, Ct))
            .Content.ReadFromJsonAsync<CorrectionWordAddedDto>(JsonOptions, Ct);
        word!.MaterialId.ShouldBe(material.Id);

        // Deleting the essay keeps what was learned from it
        (await client.DeleteAsync($"/api/essays/{essay.Id}", Ct)).EnsureSuccessStatusCode();
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Questions.SingleAsync(x => x.Id == card.QuestionId, Ct)).SourceCorrectionId.ShouldBeNull();
            (await db.DictionaryEntries.SingleAsync(x => x.Id == word.EntryId, Ct)).SourceCorrectionId.ShouldBeNull();
        }
    }

    [Fact]
    public async Task OnlyWordCorrectionsGoToTheDictionary_AndOnlyTheOwnersOnes()
    {
        var owner = Client(Guid.NewGuid());
        var (_, review) = await ReviewedAsync(owner);
        var other = Client(Guid.NewGuid());

        (await owner.GetAsync($"/api/essays/corrections/{Order(review)}/dictionary", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await owner.PostAsJsonAsync($"/api/essays/corrections/{Word(review)}/dictionary",
            new CorrectionToDictionaryDto { Term = "Innenstadt", Translation = "" }, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await other.GetAsync($"/api/essays/corrections/{Word(review)}/dictionary", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.PostAsJsonAsync($"/api/essays/corrections/{Word(review)}/dictionary",
            new CorrectionToDictionaryDto { Term = "Innenstadt", Translation = "центр" }, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.PostAsync($"/api/essays/corrections/{Order(review)}/flashcard", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ARuleBrokenInThreeEssays_IsRecurring_AndBecomesCards()
    {
        var client = Client(Guid.NewGuid());
        await ReviewedAsync(client);
        await ReviewedAsync(client);

        (await client.GetFromJsonAsync<List<RecurringMistakeDto>>("/api/essays/mistakes?language=de", JsonOptions, Ct))!.ShouldBeEmpty();

        await ReviewedAsync(client);
        var mistakes = await client.GetFromJsonAsync<List<RecurringMistakeDto>>("/api/essays/mistakes", JsonOptions, Ct);
        // Both rules of the fake review are in all three essays
        mistakes!.Select(x => x.RuleCode).OrderBy(x => x).ShouldBe(["de.vocabulary.word-choice", "de.word-order.verb-second"]);
        var order = mistakes.Single(x => x.RuleCode == "de.word-order.verb-second");
        order.Essays.ShouldBe(3);
        order.Window.ShouldBe(5);
        order.Examples.Count.ShouldBe(3);

        var cards = await (await client.PostAsJsonAsync("/api/essays/mistakes/flashcards",
            new RecurringCardsRequestDto { Language = "de", RuleCode = "de.word-order.verb-second" }, JsonOptions, Ct))
            .Content.ReadFromJsonAsync<RecurringCardsDto>(JsonOptions, Ct);
        cards!.Created.ShouldBe(3);
        var again = await (await client.PostAsJsonAsync("/api/essays/mistakes/flashcards",
            new RecurringCardsRequestDto { Language = "de", RuleCode = "de.word-order.verb-second" }, JsonOptions, Ct))
            .Content.ReadFromJsonAsync<RecurringCardsDto>(JsonOptions, Ct);
        again!.Created.ShouldBe(0);
        again.Existing.ShouldBe(3);

        // Another user sees nothing of it
        (await Client(Guid.NewGuid()).GetFromJsonAsync<List<RecurringMistakeDto>>("/api/essays/mistakes", JsonOptions, Ct))!.ShouldBeEmpty();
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
                     "corrections":[
                      {"original":"Dort ich habe","contextBefore":"gegangen. ","contextAfter":" einen","correction":"Dort habe ich","explanation":"Verb an zweiter Stelle.","category":"wordOrder","ruleCode":"de.word-order.verb-second","severity":"major"},
                      {"original":"Stadt","contextBefore":"in die ","contextAfter":" gegangen","correction":"Innenstadt","explanation":"Genauer.","category":"vocabulary","ruleCode":"de.vocabulary.word-choice","severity":"minor"}]}
                    """,
                Provider = Name,
                Model = "fake",
                InputTokens = 100,
                OutputTokens = 50,
            });
    }
}

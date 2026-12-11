using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai;
using Application.DTOs.Ai;
using Application.DTOs.Dictionary;
using Application.DTOs.Note;
using Application.DTOs.Question;
using Application.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace E2ETests.Endpoints;

// "Make me a material": questions first when the AI needs them, then notes, questions and words saved as one material
public class MaterialGenerationEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly WebApplicationFactory<Program> _host;

    public MaterialGenerationEndpointsTests(ApiFactory factory)
    {
        _host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAiProvider>();
            services.AddSingleton<IAiProvider, FakeMaterialProvider>();
        }));
    }

    private HttpClient Client()
    {
        var client = _host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, Guid.NewGuid().ToString());
        return client;
    }

    private static async Task<MaterialGenerateResultDto> ReadAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<MaterialGenerateResultDto>(JsonOptions, Ct))!;
    }

    [Fact]
    public async Task QuestionsFirst_ThenOneMaterial_AndARetryMakesNoSecond()
    {
        var client = Client();
        var requestId = Guid.NewGuid();
        var dto = new MaterialGenerateDto { Request = "Німецька A1: привітання", RequestId = requestId, Locale = "uk" };

        var asked = await ReadAsync(await client.PostAsJsonAsync("/api/ai/materials/generate", dto, JsonOptions, Ct));
        asked.Material.ShouldBeNull();
        asked.Questions!.Single().Options.ShouldBe(["A1", "A2"]);
        // Asking made nothing, so the shared quota of summaries and materials is untouched
        (await SummaryUsedAsync(client)).ShouldBe(0);

        dto.Answers = [new MaterialAnswerDto { Question = asked.Questions![0].Text, Answer = "A1" }];
        var made = await ReadAsync(await client.PostAsJsonAsync("/api/ai/materials/generate", dto, JsonOptions, Ct));
        made.Questions.ShouldBeNull();
        made.NotesCreated.ShouldBe(2);
        made.QuestionsCreated.ShouldBe(3);
        made.WordsCreated.ShouldBe(2);
        made.Material!.Title.ShouldBe("Привітання німецькою");
        // It opens on the first note, the dictionary next to it doesn't take its place
        made.Material.StartNoteId.ShouldNotBeNull();
        made.Material.StartDictionaryId.ShouldBeNull();
        (await SummaryUsedAsync(client)).ShouldBe(1);

        var materialId = made.Material.Id;
        var notes = await client.GetFromJsonAsync<List<NoteResponseDto>>($"/api/materials/{materialId}/notes", JsonOptions, Ct);
        notes!.Select(x => x.Title).ShouldBe(["Hallo", "Tschüss"], ignoreOrder: true);
        var questions = await client.GetFromJsonAsync<List<QuestionResponseDto>>($"/api/materials/{materialId}/questions", JsonOptions, Ct);
        questions!.Count.ShouldBe(3);
        questions.ShouldAllBe(x => x.NoteId != null);
        var dictionaries = await client.GetFromJsonAsync<List<DictionaryResponseDto>>($"/api/dictionaries/materials/{materialId}", JsonOptions, Ct);
        dictionaries!.Single().Title.ShouldBe("Слова");

        // The same "generate" again: its material, no second AI request
        var calls = FakeMaterialProvider.Calls;
        var again = await ReadAsync(await client.PostAsJsonAsync("/api/ai/materials/generate", dto, JsonOptions, Ct));
        again.Material!.Id.ShouldBe(materialId);
        FakeMaterialProvider.Calls.ShouldBe(calls);
    }

    [Fact]
    public async Task ARequestTooShortOrWithoutId_IsRefused()
    {
        var client = Client();

        (await client.PostAsJsonAsync("/api/ai/materials/generate",
                new MaterialGenerateDto { Request = "a", RequestId = Guid.NewGuid() }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/ai/materials/generate",
                new MaterialGenerateDto { Request = "Photosynthesis" }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private static async Task<int> SummaryUsedAsync(HttpClient client)
    {
        var usage = await client.GetFromJsonAsync<JsonElement>("/api/ai/usage", JsonOptions, Ct);
        return usage.GetProperty("features").EnumerateArray()
            .Single(x => x.GetProperty("feature").GetString() == "SummaryGeneration")
            .GetProperty("used").GetInt32();
    }

    // Asks while the schema lets it, writes once the answers are in
    private sealed class FakeMaterialProvider : IAiProvider
    {
        private static int _calls;
        public static int Calls => _calls;

        public string Name => "Anthropic";
        public bool IsConfigured => true;

        public Task<AiCompletion> CompleteAsync(AiRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            var mayAsk = request.OutputSchema.GetProperty("properties").TryGetProperty("clarify", out _);

            return Task.FromResult(new AiCompletion
            {
                Text = mayAsk ? Questions : Material,
                Provider = Name,
                Model = "fake",
                InputTokens = 1500,
                OutputTokens = mayAsk ? 80 : 4000,
            });
        }

        private const string Questions = """
            {"clarify":[{"question":"Який рівень?","options":["A1","A2"]}],"title":"","type":"topic","notes":[],"wordsLanguage":"","words":[]}
            """;

        private const string Material = """
            {"title":"Привітання німецькою","type":"practice","wordsLanguage":"German",
             "notes":[
               {"title":"Hallo","sections":[{"heading":"Як привітатися","paragraphs":["Hallo кажуть протягом усього дня."],"bullets":["Guten Morgen — до обіду"]}],
                "questions":[
                  {"type":"trueFalse","title":"Hallo — офіційне привітання","difficulty":"easy","answer":"","options":[],"isTrue":false,"explanation":"Hallo звучить невимушено."},
                  {"type":"options","title":"Як сказати «добрий ранок»?","difficulty":"easy","answer":"","options":[{"text":"Guten Morgen","isCorrect":true},{"text":"Gute Nacht","isCorrect":false}],"isTrue":false,"explanation":""}]},
               {"title":"Tschüss","sections":[{"heading":"Як попрощатися","paragraphs":["Tschüss — невимушене «бувай»."],"bullets":[]}],
                "questions":[
                  {"type":"open","title":"Як попрощатися з другом?","difficulty":"easy","answer":"Tschüss","options":[],"isTrue":false,"explanation":""}]}],
             "words":[
               {"term":"Hallo","translation":"привіт","transcription":"[ˈhalo]","partOfSpeech":"interjection","article":"","example":"Hallo, Anna!","exampleTranslation":"Привіт, Анно!"},
               {"term":"Morgen","translation":"ранок","transcription":"[ˈmɔʁɡn̩]","partOfSpeech":"noun","article":"der","example":"","exampleTranslation":""}]}
            """;
    }
}

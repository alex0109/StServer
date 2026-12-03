using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Languages are codes: the profile turns a known name into its code and refuses the rest; a dictionary keeps
// its own language, or follows the profile
public class LanguageEndpointsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public LanguageEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    [Fact]
    public async Task Profile_KeepsCodes_TurnsNamesIntoCodes_AndRefusesTheRest()
    {
        var user = _factory.CreateAuthenticatedClient(Guid.NewGuid());

        var saved = await JsonAsync(await user.PatchAsJsonAsync("/api/profile", new { studyLanguage = "de", nativeLanguage = "Ukrainian" }, Ct));
        saved.GetProperty("studyLanguage").GetString().ShouldBe("de");
        saved.GetProperty("nativeLanguage").GetString().ShouldBe("uk");

        (await user.PatchAsJsonAsync("/api/profile", new { studyLanguage = "Klingon" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var cleared = await JsonAsync(await user.PatchAsJsonAsync("/api/profile", new { studyLanguage = "" }, Ct));
        cleared.GetProperty("studyLanguage").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    private static async Task<Guid> DictionaryAsync(HttpClient user)
    {
        var material = await JsonAsync(await user.PostAsJsonAsync("/api/materials", new { title = "Ord", type = "course", status = "tolearn" }, Ct),
            HttpStatusCode.Created);
        var materialId = material.GetProperty("id").GetGuid();
        var dictionary = await JsonAsync(await user.PostAsJsonAsync($"/api/dictionaries/materials/{materialId}", new { title = "Ord" }, Ct), HttpStatusCode.Created);
        return dictionary.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Dictionary_HasItsOwnLanguage_OrFollowsTheProfile_AndOnlyForItsOwner()
    {
        var owner = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var dictionaryId = await DictionaryAsync(owner);

        var set = await JsonAsync(await owner.PutAsJsonAsync($"/api/dictionaries/{dictionaryId}/language", new { language = "nb" }, Ct));
        set.GetProperty("language").GetString().ShouldBe("nb");

        (await owner.PutAsJsonAsync($"/api/dictionaries/{dictionaryId}/language", new { language = "Norwegian" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var back = await JsonAsync(await owner.PutAsJsonAsync($"/api/dictionaries/{dictionaryId}/language", new { language = (string?)null }, Ct));
        back.GetProperty("language").ValueKind.ShouldBe(JsonValueKind.Null);

        var stranger = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        (await stranger.PutAsJsonAsync($"/api/dictionaries/{dictionaryId}/language", new { language = "de" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}

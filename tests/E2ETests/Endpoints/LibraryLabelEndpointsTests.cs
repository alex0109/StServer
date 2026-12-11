using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Library;
using Application.DTOs.Material;
using Domain.Utility.Library;
using Domain.Utility.Material;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Language, level and exam of library materials: required to publish, suggested by the author, filtered by
public class LibraryLabelEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public LibraryLabelEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private static string Body(string title, string labels) => $$$"""
        {"authorNickname":"Studytracker",{{{labels}}}"snapshot":{"title":"{{{title}}}","type":"course","link":null,
         "content":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hei"}]}]},
         "notes":[],"questions":[],"dictionaries":[]}}
        """;

    private Task<HttpResponseMessage> ImportAsync(string body) =>
        _factory.CreateAdminClient().PostAsync("/api/admin/library/items/import", new StringContent(body, Encoding.UTF8, "application/json"), Ct);

    [Fact]
    public async Task AnImport_NeedsALanguage_AndTheCatalogFiltersByIt()
    {
        var title = $"Labels {Guid.NewGuid():N}"[..20];
        (await ImportAsync(Body(title, ""))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ImportAsync(Body(title, "\"language\":\"xx\","))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ImportAsync(Body(title, "\"language\":\"it\",\"level\":\"Z9\","))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var imported = await ReadAsync<LibraryAdminImportResultDto>(await ImportAsync(Body(title, "\"language\":\"it\",\"level\":\"b1\",")));
        imported.Item.Language.ShouldBe("it");
        imported.Item.Level.ShouldBe("B1");

        var guest = _factory.CreateClientWithoutAuth();
        var italian = await ReadAsync<LibraryPageDto>(await guest.GetAsync("/api/library?language=it&pageSize=100", Ct));
        italian.Items.ShouldContain(x => x.Id == imported.Item.Id);
        italian.Items.ShouldAllBe(x => x.Language == "it");
        var spanish = await ReadAsync<LibraryPageDto>(await guest.GetAsync("/api/library?language=es&pageSize=100", Ct));
        spanish.Items.ShouldNotContain(x => x.Id == imported.Item.Id);

        // The admin gives an older item its labels
        var admin = _factory.CreateAdminClient();
        var labelled = await ReadAsync<LibraryItemSummaryDto>(await admin.PutAsJsonAsync(
            $"/api/admin/library/items/{imported.Item.Id}/labels", new LibraryLabelsDto { Language = "it", ExamFormat = "goethe" }, JsonOptions, Ct));
        labelled.ExamFormat.ShouldBe("Goethe");
        labelled.Level.ShouldBeNull();
        (await admin.PutAsJsonAsync($"/api/admin/library/items/{imported.Item.Id}/labels", new LibraryLabelsDto(), JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await _factory.CreateAuthenticatedClient(Guid.NewGuid()).PutAsJsonAsync(
            $"/api/admin/library/items/{imported.Item.Id}/labels", new LibraryLabelsDto { Language = "it" }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<Guid> MaterialWithAQuestionAsync(HttpClient client, string title)
    {
        var material = await ReadAsync<MaterialCreateResponseDto>(await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = title, Type = MaterialType.practice, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct));
        var question = await client.PostAsJsonAsync($"/api/materials/{material.Id}/questions/open", new
        {
            materialId = material.Id, title = "Hva heter du?", answer = "Jeg heter Ola", questionDifficulty = "Easy",
        }, JsonOptions, Ct);
        question.IsSuccessStatusCode.ShouldBeTrue(await question.Content.ReadAsStringAsync(Ct));
        return material.Id;
    }

    [Fact]
    public async Task TheAuthorsSuggestion_IsTakenUnlessTheAdminGivesOthers()
    {
        var authorId = Guid.NewGuid();
        var author = _factory.CreateAuthenticatedClient(authorId);
        await _factory.GrantPlanAsync(authorId, Domain.Utility.Subscription.SubscriptionTier.Plus);
        var admin = _factory.CreateAdminClient();

        var suggested = await ReadAsync<LibraryRequestDto>(await author.PostAsJsonAsync("/api/library/requests", new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = await MaterialWithAQuestionAsync(author, $"Norsk {Guid.NewGuid():N}"[..20]),
            AuthorNickname = "Ola", Language = "nb", Level = "a1",
        }, JsonOptions, Ct));
        suggested.Language.ShouldBe("nb");
        suggested.Level.ShouldBe("A1");
        (await ReadAsync<LibraryRequestDto>(await admin.PostAsync($"/api/admin/library/requests/{suggested.Id}/approve", null, Ct)))
            .Status.ShouldBe(LibraryRequestStatus.Approved);

        var bare = await ReadAsync<LibraryRequestDto>(await author.PostAsJsonAsync("/api/library/requests", new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = await MaterialWithAQuestionAsync(author, $"Bare {Guid.NewGuid():N}"[..20]),
            AuthorNickname = "Ola",
        }, JsonOptions, Ct));
        // No language anywhere: not published until the admin gives one
        (await admin.PostAsync($"/api/admin/library/requests/{bare.Id}/approve", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.PostAsJsonAsync($"/api/admin/library/requests/{bare.Id}/approve", new LibraryLabelsDto { Language = "other" }, JsonOptions, Ct))
            .IsSuccessStatusCode.ShouldBeTrue();

        var mine = await ReadAsync<List<LibraryRequestDto>>(await author.GetAsync("/api/library/requests", Ct));
        mine.ShouldAllBe(x => x.Status == LibraryRequestStatus.Approved);
    }
}

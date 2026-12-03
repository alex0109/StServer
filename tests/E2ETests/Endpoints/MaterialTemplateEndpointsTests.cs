using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Material;
using Domain.Utility.Material;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// A material made from scratch starts with its type's template; copies from the library don't.
// Every test has its own user, so they can run in parallel on the shared database
public class MaterialTemplateEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public MaterialTemplateEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, MaterialType type, Guid? requestId = null, string? locale = "uk") =>
        client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = $"{type} material", Type = type, Status = MaterialStatus.inprocess, RequestId = requestId, Locale = locale,
        }, JsonOptions, Ct);

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    [Fact]
    public async Task TheTypes_AreListed()
    {
        var types = await ReadAsync<List<MaterialTypeInfoDto>>(await _factory.CreateAuthenticatedClient(Guid.NewGuid()).GetAsync("/api/material-types", Ct));

        types.Count.ShouldBe(Enum.GetValues<MaterialType>().Length);
        types.Single(x => x.Type == MaterialType.course).FirstScreen.ShouldBe(MaterialFirstScreen.Dictionary);
    }

    [Fact]
    public async Task ACourse_StartsWithADictionary_AndALecture_WithNotes()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());

        var course = await ReadAsync<MaterialCreateResponseDto>(await CreateAsync(client, MaterialType.course));
        course.FirstScreen.ShouldBe(MaterialFirstScreen.Dictionary);
        course.StartDictionaryId.ShouldNotBeNull();
        var dictionary = await WithDbAsync(db => db.Dictionaries.AsNoTracking().SingleAsync(x => x.MaterialId == course.Id, Ct));
        dictionary.Id.ShouldBe(course.StartDictionaryId!.Value);
        dictionary.Title.ShouldBe("Слова");

        var lecture = await ReadAsync<MaterialCreateResponseDto>(await CreateAsync(client, MaterialType.lecture, locale: "en-GB"));
        lecture.FirstScreen.ShouldBe(MaterialFirstScreen.Note);
        lecture.Notes!.Single().Id.ShouldBe(lecture.StartNoteId!.Value);
        lecture.Notes!.Single().Title.ShouldBe("Notes");
        lecture.Notes!.Single().TextContent!.Content.Count(x => x.Type == "heading").ShouldBe(3);

        // An article starts empty
        var article = await ReadAsync<MaterialCreateResponseDto>(await CreateAsync(client, MaterialType.article));
        article.FirstScreen.ShouldBe(MaterialFirstScreen.Text);
        article.StartNoteId.ShouldBeNull();
        article.StartDictionaryId.ShouldBeNull();
        (await WithDbAsync(db => db.Notes.CountAsync(x => x.MaterialId == article.Id, Ct))).ShouldBe(0);
    }

    [Fact]
    public async Task ATest_GetsHalfAnHour()
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());

        var test = await ReadAsync<MaterialCreateResponseDto>(await CreateAsync(client, MaterialType.test));

        var assessment = await WithDbAsync(db => db.Assessments.AsNoTracking().SingleAsync(x => x.MaterialId == test.Id, Ct));
        assessment.TimerMinutes.ShouldBe(30);
        assessment.Difficulties.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARetriedCreate_GivesTheSameMaterial()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var requestId = Guid.NewGuid();

        var first = await ReadAsync<MaterialCreateResponseDto>(await CreateAsync(client, MaterialType.book, requestId));
        var again = await ReadAsync<MaterialCreateResponseDto>(await CreateAsync(client, MaterialType.book, requestId));

        again.Id.ShouldBe(first.Id);
        again.StartNoteId.ShouldBe(first.StartNoteId);
        (await WithDbAsync(db => db.Materials.CountAsync(x => x.UserId == userId, Ct))).ShouldBe(1);
        (await WithDbAsync(db => db.Notes.CountAsync(x => x.UserId == userId, Ct))).ShouldBe(1);

        // Another user's request id is theirs alone
        var other = await ReadAsync<MaterialCreateResponseDto>(await CreateAsync(_factory.CreateAuthenticatedClient(Guid.NewGuid()), MaterialType.book, requestId));
        other.Id.ShouldNotBe(first.Id);

        (await CreateAsync(client, MaterialType.book, Guid.Empty)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ALibraryCopy_GetsNoTemplate()
    {
        var title = $"Course {Guid.NewGuid():N}"[..20];
        var body = $$$"""
            {"authorNickname":"Studytracker","language":"nb","snapshot":{"title":"{{{title}}}","type":"course","link":null,
             "content":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hei"}]}]},
             "notes":[],"questions":[],"dictionaries":[]}}
            """;
        var imported = await _factory.CreateAdminClient().PostAsync("/api/admin/library/items/import",
            new StringContent(body, Encoding.UTF8, "application/json"), Ct);
        imported.StatusCode.ShouldBe(HttpStatusCode.OK, await imported.Content.ReadAsStringAsync(Ct));
        var itemId = (await imported.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("item").GetProperty("id").GetGuid();

        var userId = Guid.NewGuid();
        var added = await _factory.CreateAuthenticatedClient(userId).PostAsync($"/api/library/{itemId}/import", null, Ct);
        added.StatusCode.ShouldBe(HttpStatusCode.OK, await added.Content.ReadAsStringAsync(Ct));

        var material = await WithDbAsync(db => db.Materials.AsNoTracking()
            .Include(x => x.Dictionaries).Include(x => x.Notes)
            .SingleAsync(x => x.UserId == userId, Ct));
        material.Type.ShouldBe(MaterialType.course);
        material.Dictionaries.ShouldBeEmpty();
        material.Notes.ShouldBeEmpty();
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// A locked library copy: every way to change or delete a library row answers 403, the learner's own rows and
// personal fields still work
public class LockedCopyEndpointsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public LockedCopyEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static string Payload(string title) => $$$"""
        {
          "authorNickname": "Studytracker", "language": "de",
          "snapshot": {
            "title": "{{{title}}}",
            "type": "practice",
            "notes": [{"key":1,"title":"Артиклі","type":"text","textContent":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"der, die, das"}]}]}}],
            "questions": [
              {"title":"Перекладіть","answer":"der Tisch","questionType":"Open","questionDifficulty":"Easy","options":[]}
            ],
            "dictionaries": [{"title":"Слова","entries":[
              {"key":1,"term":"der Tisch","translation":"стіл","synonyms":[],"position":0}
            ]}]
          }
        }
        """;

    private record Copy(Guid MaterialId, Guid NoteId, Guid QuestionId, Guid DictionaryId, Guid EntryId);

    private async Task<(HttpClient Client, Copy Copy)> LockedCopyAsync()
    {
        var title = $"Locked {Guid.NewGuid():N}"[..20];
        var import = await _factory.CreateAdminClient().PostAsync("/api/admin/library/items/import",
            new StringContent(Payload(title), Encoding.UTF8, "application/json"), Ct);
        import.StatusCode.ShouldBe(HttpStatusCode.OK, await import.Content.ReadAsStringAsync(Ct));
        var itemId = (await import.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("item").GetProperty("id").GetGuid();

        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var added = await client.PostAsync($"/api/library/{itemId}/import", null, Ct);
        added.StatusCode.ShouldBe(HttpStatusCode.OK, await added.Content.ReadAsStringAsync(Ct));

        // New copies are locked only once updates ship; here the lock is set directly
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var material = await db.Materials
            .Include(x => x.Notes)
            .Include(x => x.Questions)
            .Include(x => x.Dictionaries).ThenInclude(x => x.Entries)
            .SingleAsync(x => x.UserId == userId && x.ImportedFromLibraryItemId == itemId, Ct);
        material.LockedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Ct);

        var dictionary = material.Dictionaries.Single();
        return (client, new Copy(material.Id, material.Notes.Single().Id, material.Questions.Single().Id, dictionary.Id,
            dictionary.Entries.Single().Id));
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object? body = null) =>
        client.SendAsync(new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) }, Ct);

    [Fact]
    public async Task EveryChangeToALibraryRow_IsForbidden()
    {
        var (client, copy) = await LockedCopyAsync();
        var m = copy.MaterialId;

        var refused = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Patch, $"/api/materials/{m}", new { title = "Mine" }),
            (HttpMethod.Patch, $"/api/materials/{m}/questions/{copy.QuestionId}", new { title = "Mine" }),
            (HttpMethod.Delete, $"/api/materials/{m}/questions/{copy.QuestionId}", null),
            (HttpMethod.Patch, $"/api/materials/{m}/notes/{copy.NoteId}", new { title = "Mine" }),
            (HttpMethod.Delete, $"/api/materials/{m}/notes/{copy.NoteId}", null),
            (HttpMethod.Put, $"/api/dictionaries/{copy.DictionaryId}", new { title = "Mine" }),
            (HttpMethod.Put, $"/api/dictionaries/entries/{copy.EntryId}", new { translation = "столик" }),
            (HttpMethod.Delete, $"/api/dictionaries/entries/{copy.EntryId}", null),
            (HttpMethod.Patch, $"/api/dictionaries/{copy.DictionaryId}/entries/reorder", new { entryIds = new[] { copy.EntryId } }),
            (HttpMethod.Delete, $"/api/dictionaries/{copy.DictionaryId}", null),
            (HttpMethod.Post, $"/api/materials/{m}/share", null),
        };

        foreach (var (method, url, body) in refused)
        {
            var response = await Send(client, method, url, body);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{method} {url}: {await response.Content.ReadAsStringAsync(Ct)}");
        }

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Questions.SingleAsync(x => x.Id == copy.QuestionId, Ct)).DeletedAt.ShouldBeNull();
        (await db.Notes.AnyAsync(x => x.Id == copy.NoteId, Ct)).ShouldBeTrue();
        (await db.DictionaryEntries.SingleAsync(x => x.Id == copy.EntryId, Ct)).Translation.ShouldBe("стіл");
        (await db.Dictionaries.AnyAsync(x => x.Id == copy.DictionaryId, Ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task PersonalFieldsAndOwnRows_StillWork()
    {
        var (client, copy) = await LockedCopyAsync();
        var m = copy.MaterialId;

        (await Send(client, HttpMethod.Patch, $"/api/materials/{m}", new { status = "inprocess" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Send(client, HttpMethod.Put, $"/api/dictionaries/entries/{copy.EntryId}", new { isArchived = true })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var own = await Send(client, HttpMethod.Post, $"/api/materials/{m}/questions/open",
            new { materialId = m, title = "Моє питання", answer = "Так", questionDifficulty = "Easy" });
        own.StatusCode.ShouldBe(HttpStatusCode.Created, await own.Content.ReadAsStringAsync(Ct));
        var ownQuestion = await own.Content.ReadFromJsonAsync<JsonElement>(Ct);
        ownQuestion.GetProperty("isSynced").GetBoolean().ShouldBeFalse();
        var ownId = ownQuestion.GetProperty("id").GetGuid();

        (await Send(client, HttpMethod.Patch, $"/api/materials/{m}/questions/{ownId}", new { title = "Краще питання" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Send(client, HttpMethod.Delete, $"/api/materials/{m}/questions/{ownId}", null))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var material = await client.GetFromJsonAsync<JsonElement>($"/api/materials/{m}", Ct);
        material.GetProperty("isLocked").GetBoolean().ShouldBeTrue();
        material.GetProperty("libraryItemId").GetGuid().ShouldNotBe(Guid.Empty);
        material.GetProperty("status").GetString().ShouldBe("inprocess");

        var question = await client.GetFromJsonAsync<JsonElement>($"/api/materials/{m}/questions/{copy.QuestionId}", Ct);
        question.GetProperty("isSynced").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task AnotherUser_StillGetsNotFound_NotForbidden()
    {
        var (_, copy) = await LockedCopyAsync();
        var stranger = _factory.CreateAuthenticatedClient(Guid.NewGuid());

        var response = await Send(stranger, HttpMethod.Patch, $"/api/materials/{copy.MaterialId}/questions/{copy.QuestionId}",
            new { title = "Mine" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Unlocking_MakesEverythingEditable_AndCantBeRepeated()
    {
        var (client, copy) = await LockedCopyAsync();

        var unconfirmed = await Send(client, HttpMethod.Post, $"/api/materials/{copy.MaterialId}/unlock", new { confirm = false });
        unconfirmed.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var unlock = await Send(client, HttpMethod.Post, $"/api/materials/{copy.MaterialId}/unlock", new { confirm = true });
        unlock.StatusCode.ShouldBe(HttpStatusCode.OK, await unlock.Content.ReadAsStringAsync(Ct));
        (await unlock.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("isLocked").GetBoolean().ShouldBeFalse();

        (await Send(client, HttpMethod.Patch, $"/api/materials/{copy.MaterialId}/questions/{copy.QuestionId}", new { title = "Моє тепер" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Send(client, HttpMethod.Post, $"/api/materials/{copy.MaterialId}/unlock", new { confirm = true }))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var stranger = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        (await Send(stranger, HttpMethod.Post, $"/api/materials/{copy.MaterialId}/unlock", new { confirm = true }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}

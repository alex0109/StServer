using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Library;
using Application.Sync;
using Domain.Utility.Material;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Copies made before locking existed: a dry run first, then the real run locks those that still match the library.
// One test in its own class, so the report counts only its own copies
public class LibraryCopyLockEndpointsTests : IClassFixture<ApiFactory>
{
    private const string ImportUrl = "/api/admin/library/items/import";
    private const string LockUrl = "/api/admin/library/copies/lock";

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public LibraryCopyLockEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static string Payload(string title) => $$$"""
        {
          "authorNickname": "Studytracker", "language": "de",
          "snapshot": {
            "title": "{{{title}}}",
            "type": "practice",
            "content": {"type":"doc","content":[{"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"Вступ"}]},{"type":"paragraph","content":[{"type":"text","text":"Текст ","marks":[{"type":"bold"}]}]}]},
            "notes": [{"key":1,"title":"Артиклі","type":"text","textContent":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"der, die, das"}]}]}}],
            "questions": [
              {"title":"Перекладіть","answer":"der Tisch","questionType":"Open","questionDifficulty":"Easy","noteKey":1,"options":[]},
              {"title":"Який артикль?","questionType":"Options","questionDifficulty":"Easy",
               "options":[{"name":"der","position":0,"isCorrect":true},{"name":"die","position":1,"isCorrect":false}]}
            ],
            "dictionaries": [{"title":"Слова","entries":[
              {"key":1,"term":"Tisch","translation":"стіл","partOfSpeech":"Noun","article":"der","synonyms":[],"position":0},
              {"key":2,"term":"gut","translation":"добрий","synonyms":[],"position":1}
            ]}]
          }
        }
        """;

    // A learner's copy as it was made before locking: no keys, follows nothing
    private async Task<(HttpClient Client, Guid MaterialId)> OldCopyAsync(Guid itemId)
    {
        var client = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var added = await client.PostAsync($"/api/library/{itemId}/import", null, Ct);
        added.StatusCode.ShouldBe(HttpStatusCode.OK, await added.Content.ReadAsStringAsync(Ct));
        var materialId = (await added.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Materials.Where(x => x.Id == materialId).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LockedAt, (DateTime?)null)
            .SetProperty(x => x.SyncSourceType, (SyncSourceType?)null)
            .SetProperty(x => x.SyncSourceId, (Guid?)null)
            .SetProperty(x => x.SyncedVersion, (int?)null)
            .SetProperty(x => x.SyncedAt, (DateTime?)null), Ct);
        await db.Notes.Where(x => x.MaterialId == materialId).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourceKey, (Guid?)null), Ct);
        await db.Dictionaries.Where(x => x.MaterialId == materialId).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourceKey, (Guid?)null), Ct);
        await db.DictionaryEntries.Where(x => x.Dictionary.MaterialId == materialId).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourceKey, (Guid?)null), Ct);
        await db.Questions.Where(x => x.MaterialId == materialId).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourceKey, (Guid?)null), Ct);
        await db.Options.Where(x => x.Question.MaterialId == materialId).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourceKey, (Guid?)null), Ct);

        return (client, materialId);
    }

    private async Task<JsonElement> RunAsync(bool dryRun)
    {
        var response = await _factory.CreateAdminClient().PostAsync($"{LockUrl}?dryRun={dryRun.ToString().ToLowerInvariant()}", null, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    [Fact]
    public async Task OldCopies_AreLockedOnlyWhenTheyMatch_AfterADryRun_AndThenFollowUpdates()
    {
        var import = await _factory.CreateAdminClient()
            .PostAsync(ImportUrl, new StringContent(Payload($"Old {Guid.NewGuid():N}"[..20]), Encoding.UTF8, "application/json"), Ct);
        import.StatusCode.ShouldBe(HttpStatusCode.OK, await import.Content.ReadAsStringAsync(Ct));
        var itemId = (await import.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("item").GetProperty("id").GetGuid();

        var (_, unchanged) = await OldCopyAsync(itemId);
        var (editorClient, edited) = await OldCopyAsync(itemId);
        var (ownClient, withOwn) = await OldCopyAsync(itemId);

        Guid editedQuestion;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            editedQuestion = (await db.Questions.FirstAsync(x => x.MaterialId == edited && x.QuestionType == Domain.Utility.Question.QuestionType.Open, Ct)).Id;
        }
        (await editorClient.PatchAsJsonAsync($"/api/materials/{edited}/questions/{editedQuestion}", new { title = "Моє формулювання" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ownClient.PostAsJsonAsync($"/api/materials/{withOwn}/questions/open",
                new { materialId = withOwn, title = "Моє питання", answer = "так", questionDifficulty = "Easy" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        // The dry run tells what would happen and changes nothing
        var dryRun = await RunAsync(dryRun: true);
        dryRun.GetProperty("dryRun").GetBoolean().ShouldBeTrue();
        dryRun.GetProperty("copies").GetInt32().ShouldBe(3);
        dryRun.GetProperty("locked").GetInt32().ShouldBe(2);
        dryRun.GetProperty("modified").GetInt32().ShouldBe(1);
        dryRun.GetProperty("ambiguous").GetInt32().ShouldBe(0);
        var detail = dryRun.GetProperty("details").EnumerateArray().Single();
        detail.GetProperty("materialId").GetGuid().ShouldBe(edited);
        detail.GetProperty("reasons").EnumerateArray().First().GetString()!.ShouldContain("Question");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Materials.CountAsync(x => x.ImportedFromLibraryItemId == itemId && x.LockedAt != null, Ct)).ShouldBe(0);
        }

        var run = await RunAsync(dryRun: false);
        run.GetProperty("locked").GetInt32().ShouldBe(2);
        run.GetProperty("failed").GetInt32().ShouldBe(0);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var copies = await db.Materials.Where(x => x.ImportedFromLibraryItemId == itemId).ToDictionaryAsync(x => x.Id, Ct);
            copies[unchanged].LockedAt.ShouldNotBeNull();
            copies[unchanged].SyncSourceId.ShouldBe(itemId);
            copies[withOwn].LockedAt.ShouldNotBeNull();
            copies[edited].LockedAt.ShouldBeNull();

            (await db.Questions.CountAsync(x => x.MaterialId == unchanged && x.SourceKey == null, Ct)).ShouldBe(0);
            (await db.Options.CountAsync(x => x.Question.MaterialId == unchanged && x.SourceKey == null, Ct)).ShouldBe(0);
            (await db.DictionaryEntries.CountAsync(x => x.Dictionary.MaterialId == unchanged && x.SourceKey == null, Ct)).ShouldBe(0);
            (await db.Questions.SingleAsync(x => x.MaterialId == withOwn && x.Title == "Моє питання", Ct)).SourceKey.ShouldBeNull();
            (await db.Questions.CountAsync(x => x.MaterialId == edited && x.SourceKey != null, Ct)).ShouldBe(0);
        }

        // Running again changes nothing: the locked ones are not looked at, the changed one stays as it is
        var again = await RunAsync(dryRun: false);
        again.GetProperty("copies").GetInt32().ShouldBe(1);
        again.GetProperty("locked").GetInt32().ShouldBe(0);
        again.GetProperty("modified").GetInt32().ShouldBe(1);

        // A locked old copy now follows the library like a new one
        LibrarySnapshot snapshot;
        using (var scope = _factory.Services.CreateScope())
        {
            var item = await scope.ServiceProvider.GetRequiredService<AppDbContext>().LibraryItems.SingleAsync(x => x.Id == itemId, Ct);
            snapshot = LibrarySnapshotJson.FromDocument(item.Snapshot);
        }
        snapshot.Questions[1].Title = "Який артикль у слова Tisch?";
        var body = JsonSerializer.Serialize(new { authorNickname = "Studytracker", snapshot }, LibrarySnapshotJson.Options);
        (await _factory.CreateAdminClient().PostAsync(ImportUrl, new StringContent(body, Encoding.UTF8, "application/json"), Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var report = await scope.ServiceProvider.GetRequiredService<ICopySyncService>().SyncSourceAsync(SyncSourceType.Library, itemId, Ct);
            report.Synced.ShouldBe(2);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Questions.AnyAsync(x => x.MaterialId == unchanged && x.Title == "Який артикль у слова Tisch?", Ct)).ShouldBeTrue();
            (await db.Questions.AnyAsync(x => x.MaterialId == edited && x.Title == "Який артикль у слова Tisch?", Ct)).ShouldBeFalse();
        }

        var user = await _factory.CreateAuthenticatedClient(Guid.NewGuid()).PostAsync(LockUrl, null, Ct);
        user.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}

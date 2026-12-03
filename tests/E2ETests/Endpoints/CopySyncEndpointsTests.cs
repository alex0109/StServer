using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Library;
using Application.Sync;
using Domain.Entities;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Question;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// A new library version reaches locked copies through the real database: rows are updated in place, progress stays
// unless the right answer changed, the learner's own rows are left alone
public class CopySyncEndpointsTests : IClassFixture<ApiFactory>
{
    private const string ImportUrl = "/api/admin/library/items/import";

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public CopySyncEndpointsTests(ApiFactory factory)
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
              {"title":"Перекладіть","answer":"der Tisch","questionType":"Open","questionDifficulty":"Easy","options":[]},
              {"title":"Який артикль?","questionType":"Options","questionDifficulty":"Easy",
               "options":[{"name":"der","position":0,"isCorrect":true},{"name":"die","position":1,"isCorrect":false}]}
            ],
            "dictionaries": [{"title":"Слова","entries":[
              {"key":1,"term":"der Tisch","translation":"стіл","synonyms":[],"position":0},
              {"key":2,"term":"gut","translation":"добрий","synonyms":[],"position":1}
            ]}]
          }
        }
        """;

    private async Task<Guid> PublishAsync(string title)
    {
        var response = await _factory.CreateAdminClient()
            .PostAsync(ImportUrl, new StringContent(Payload(title), Encoding.UTF8, "application/json"), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("item").GetProperty("id").GetGuid();
    }

    // A learner adds the item; the copy is locked by hand while new copies are not locked yet
    private async Task<(Guid UserId, Guid MaterialId)> LockedCopyAsync(Guid itemId)
    {
        var userId = Guid.NewGuid();
        var added = await _factory.CreateAuthenticatedClient(userId).PostAsync($"/api/library/{itemId}/import", null, Ct);
        added.StatusCode.ShouldBe(HttpStatusCode.OK, await added.Content.ReadAsStringAsync(Ct));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var material = await db.Materials.SingleAsync(x => x.UserId == userId && x.ImportedFromLibraryItemId == itemId, Ct);
        material.LockedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Ct);

        return (userId, material.Id);
    }

    // The next version as the admin would send it: the published file with its keys, changed
    private async Task PublishNextVersionAsync(Guid itemId, Action<LibrarySnapshot> change)
    {
        LibrarySnapshot snapshot;
        string title;
        using (var scope = _factory.Services.CreateScope())
        {
            var item = await scope.ServiceProvider.GetRequiredService<AppDbContext>().LibraryItems.SingleAsync(x => x.Id == itemId, Ct);
            snapshot = LibrarySnapshotJson.FromDocument(item.Snapshot);
            title = item.Title;
        }

        change(snapshot);
        snapshot.Title = title;
        var body = JsonSerializer.Serialize(new { authorNickname = "Studytracker", snapshot }, LibrarySnapshotJson.Options);
        var response = await _factory.CreateAdminClient()
            .PostAsync(ImportUrl, new StringContent(body, Encoding.UTF8, "application/json"), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<CopySourceReport> SyncAsync(Guid itemId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICopySyncService>().SyncSourceAsync(SyncSourceType.Library, itemId, Ct);
    }

    [Fact]
    public async Task ANewVersion_ReachesEveryLockedCopy_AndKeepsWhatShouldStay()
    {
        var itemId = await PublishAsync($"Sync {Guid.NewGuid():N}"[..20]);
        var (learner, copyId) = await LockedCopyAsync(itemId);
        var (_, otherCopyId) = await LockedCopyAsync(itemId);

        Guid openId, choiceId, tischId, gutId, ownId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var questions = await db.Questions.Where(x => x.MaterialId == copyId).ToListAsync(Ct);
            openId = questions.Single(x => x.QuestionType == QuestionType.Open).Id;
            choiceId = questions.Single(x => x.QuestionType == QuestionType.Options).Id;
            var words = await db.DictionaryEntries.Where(x => x.Dictionary.MaterialId == copyId).ToListAsync(Ct);
            tischId = words.Single(x => x.Term == "der Tisch").Id;
            gutId = words.Single(x => x.Term == "gut").Id;

            // The learner has learnt both questions and a word, and wrote a question of their own
            foreach (var id in new[] { openId, choiceId })
                db.QuestionProgresses.Add(new QuestionProgress
                {
                    QuestionId = id, UserId = learner, State = FlashcardState.Review, Due = DateTime.UtcNow.AddDays(5), Reps = 3,
                    CreatedAt = DateTime.UtcNow,
                });
            db.DictionaryEntryProgresses.Add(new DictionaryEntryProgress
            {
                EntryId = gutId, UserId = learner, State = FlashcardState.Review, Due = DateTime.UtcNow.AddDays(5), Reps = 3,
                CreatedAt = DateTime.UtcNow,
            });
            var own = new Question
            {
                Id = Guid.NewGuid(), UserId = learner, MaterialId = copyId, DictionaryEntryId = tischId, Title = "Мій стіл?",
                Answer = "стіл", QuestionType = QuestionType.Open, CreatedAt = DateTime.UtcNow,
            };
            db.Questions.Add(own);
            ownId = own.Id;
            await db.SaveChangesAsync(Ct);
        }

        await PublishNextVersionAsync(itemId, snapshot =>
        {
            snapshot.Questions[0].Title = "Перекладіть українською";
            foreach (var option in snapshot.Questions[1].Options) option.IsCorrect = !option.IsCorrect;
            snapshot.Questions.Add(new LibraryQuestionSnapshot
            {
                Title = "Нове питання", Answer = "так", QuestionType = QuestionType.Open, QuestionDifficulty = QuestionDifficulty.Easy,
            });
            snapshot.Dictionaries[0].Entries.RemoveAll(x => x.Term == "der Tisch");
            snapshot.Dictionaries[0].Entries.Single(x => x.Term == "gut").Example = "Das ist gut.";
        });

        var report = await SyncAsync(itemId);
        report.Synced.ShouldBe(2);
        report.Failed.ShouldBe(0);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var copy = await db.Materials.SingleAsync(x => x.Id == copyId, Ct);
            copy.SyncedVersion.ShouldBe(2);

            var open = await db.Questions.Include(x => x.Progress).SingleAsync(x => x.Id == openId, Ct);
            open.Title.ShouldBe("Перекладіть українською");
            open.Progress.ShouldNotBeNull();

            var choice = await db.Questions.Include(x => x.Progress).Include(x => x.Options).SingleAsync(x => x.Id == choiceId, Ct);
            choice.Progress.ShouldBeNull();
            choice.Options.Single(x => x.IsCorrect).Name.ShouldBe("die");

            (await db.Questions.AnyAsync(x => x.MaterialId == copyId && x.Title == "Нове питання" && x.SourceKey != null, Ct)).ShouldBeTrue();
            (await db.DictionaryEntries.AnyAsync(x => x.Id == tischId, Ct)).ShouldBeFalse();

            var gut = await db.DictionaryEntries.Include(x => x.Progress).SingleAsync(x => x.Id == gutId, Ct);
            gut.Example.ShouldBe("Das ist gut.");
            gut.Progress.ShouldNotBeNull();

            var own = await db.Questions.SingleAsync(x => x.Id == ownId, Ct);
            own.DeletedAt.ShouldBeNull();
            own.DictionaryEntryId.ShouldBeNull();

            (await db.Materials.SingleAsync(x => x.Id == otherCopyId, Ct)).SyncedVersion.ShouldBe(2);
            (await db.Questions.CountAsync(x => x.MaterialId == otherCopyId && x.DeletedAt == null, Ct)).ShouldBe(3);
        }

        // Running again finds nothing to do
        var again = await SyncAsync(itemId);
        again.Copies.ShouldBe(0);
    }

    [Fact]
    public async Task ARemovedItem_LeavesItsCopiesAsTheyAre_MarkedAsGone()
    {
        var itemId = await PublishAsync($"Gone {Guid.NewGuid():N}"[..20]);
        var (learner, copyId) = await LockedCopyAsync(itemId);

        var removed = await _factory.CreateAdminClient().DeleteAsync($"/api/admin/library/items/{itemId}", Ct);
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var report = await SyncAsync(itemId);
        report.IsGone.ShouldBeTrue();
        report.MarkedGone.ShouldBe(1);

        var material = await _factory.CreateAuthenticatedClient(learner).GetFromJsonAsync<JsonElement>($"/api/materials/{copyId}", Ct);
        material.GetProperty("sourceRemoved").GetBoolean().ShouldBeTrue();
        material.GetProperty("isLocked").GetBoolean().ShouldBeTrue();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Questions.CountAsync(x => x.MaterialId == copyId && x.DeletedAt == null, Ct)).ShouldBe(2);
    }

    [Fact]
    public async Task ANewCopy_IsLocked_AndOnceUnlockedGetsNoUpdates()
    {
        var itemId = await PublishAsync($"Free {Guid.NewGuid():N}"[..20]);
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var added = await client.PostAsync($"/api/library/{itemId}/import", null, Ct);
        added.StatusCode.ShouldBe(HttpStatusCode.OK);
        var copy = await added.Content.ReadFromJsonAsync<JsonElement>(Ct);
        copy.GetProperty("isLocked").GetBoolean().ShouldBeTrue();

        var unlock = await client.PostAsJsonAsync($"/api/materials/{copy.GetProperty("id").GetGuid()}/unlock", new { confirm = true }, Ct);
        unlock.StatusCode.ShouldBe(HttpStatusCode.OK);

        await PublishNextVersionAsync(itemId, snapshot => snapshot.Questions[0].Title = "Змінене питання");
        var report = await SyncAsync(itemId);

        report.Copies.ShouldBe(0);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Questions.AnyAsync(x => x.Material.UserId == userId && x.Title == "Змінене питання", Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task AWordMovedToANewDictionary_KeepsItsProgress_AndAnEmptiedDictionaryGoes()
    {
        var itemId = await PublishAsync($"Move {Guid.NewGuid():N}"[..20]);
        var (learner, copyId) = await LockedCopyAsync(itemId);

        Guid gutId, oldDictionaryId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var gut = await db.DictionaryEntries.Include(x => x.Dictionary)
                .SingleAsync(x => x.Dictionary.MaterialId == copyId && x.Term == "gut", Ct);
            gutId = gut.Id;
            oldDictionaryId = gut.DictionaryId;
            db.DictionaryEntryProgresses.Add(new DictionaryEntryProgress
            {
                EntryId = gutId, UserId = learner, State = FlashcardState.Review, Due = DateTime.UtcNow.AddDays(3), Reps = 2,
                CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }

        await PublishNextVersionAsync(itemId, snapshot =>
        {
            var gut = snapshot.Dictionaries[0].Entries.Single(x => x.Term == "gut");
            snapshot.Dictionaries.Clear();
            snapshot.Dictionaries.Add(new LibraryDictionarySnapshot { Title = "Прикметники", Entries = [gut] });
        });

        var report = await SyncAsync(itemId);
        report.Failed.ShouldBe(0);

        using var check = _factory.Services.CreateScope();
        var data = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var moved = await data.DictionaryEntries.Include(x => x.Dictionary).Include(x => x.Progress).SingleAsync(x => x.Id == gutId, Ct);
        moved.Dictionary.Title.ShouldBe("Прикметники");
        moved.Progress.ShouldNotBeNull();
        (await data.Dictionaries.AnyAsync(x => x.Id == oldDictionaryId, Ct)).ShouldBeFalse();
        (await data.DictionaryEntries.AnyAsync(x => x.Dictionary.MaterialId == copyId && x.Term == "der Tisch", Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task TheAdminSees_HowCopiesFollowAnItem()
    {
        var itemId = await PublishAsync($"Stats {Guid.NewGuid():N}"[..20]);
        await LockedCopyAsync(itemId);
        var ownerClient = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var own = await ownerClient.PostAsync($"/api/library/{itemId}/import", null, Ct);
        own.StatusCode.ShouldBe(HttpStatusCode.OK);
        var ownId = (await own.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await ownerClient.PostAsJsonAsync($"/api/materials/{ownId}/unlock", new { confirm = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await PublishNextVersionAsync(itemId, snapshot => snapshot.Questions[0].Title = "Нова версія");

        var stats = await _factory.CreateAdminClient().GetFromJsonAsync<JsonElement>("/api/admin/library/copies", Ct);
        var item = stats.EnumerateArray().Single(x => x.GetProperty("itemId").GetGuid() == itemId);

        item.GetProperty("version").GetInt32().ShouldBe(2);
        item.GetProperty("locked").GetInt32().ShouldBe(1);
        item.GetProperty("lagging").GetInt32().ShouldBe(1);
        item.GetProperty("unlocked").GetInt32().ShouldBe(1);
        item.GetProperty("free").GetInt32().ShouldBe(0);

        await SyncAsync(itemId);
        var after = await _factory.CreateAdminClient().GetFromJsonAsync<JsonElement>("/api/admin/library/copies", Ct);
        after.EnumerateArray().Single(x => x.GetProperty("itemId").GetGuid() == itemId).GetProperty("lagging").GetInt32().ShouldBe(0);

        var user = await _factory.CreateAuthenticatedClient(Guid.NewGuid()).GetAsync("/api/admin/library/copies", Ct);
        user.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}

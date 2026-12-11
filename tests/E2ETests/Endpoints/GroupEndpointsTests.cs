using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Interfaces;
using Domain.Utility.Material;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Groups end to end: a link, a copy for every member that follows the owner's material, and nothing a member
// may do to it beyond what a locked copy allows. Leaving and removal stop the copy, never delete it
public class GroupEndpointsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public GroupEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<(HttpClient Client, Guid UserId)> UserAsync(string nickname = "Olena")
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        (await client.PatchAsJsonAsync("/api/profile", new { nickname }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        return (client, userId);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).TryGetProperty("code", out var code) ? code.GetString() : null;

    // A material of the owner with one question
    private static async Task<(Guid MaterialId, Guid QuestionId)> MaterialAsync(HttpClient owner)
    {
        var material = await JsonAsync(await owner.PostAsJsonAsync("/api/materials",
            new { title = "Німецька: артиклі", type = "lecture", status = "tolearn" }, Ct), HttpStatusCode.Created);
        var materialId = material.GetProperty("id").GetGuid();
        var question = await JsonAsync(await owner.PostAsJsonAsync($"/api/materials/{materialId}/questions/open",
            new { materialId, title = "der, die oder das: Tisch?", answer = "der", questionDifficulty = "Easy" }, Ct), HttpStatusCode.Created);
        return (materialId, question.GetProperty("id").GetGuid());
    }

    private static async Task<JsonElement> CreateAsync(HttpClient owner, Guid materialId, string mode = "Individual") =>
        await JsonAsync(await owner.PostAsJsonAsync("/api/groups", new { materialId, streakMode = mode }, Ct));

    private static Task<HttpResponseMessage> JoinAsync(HttpClient user, string token) =>
        user.PostAsJsonAsync("/api/groups/invites/join", new { token }, Ct);

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<AppDbContext, Task<T>> action) =>
        InScopeAsync(sp => action(sp.GetRequiredService<AppDbContext>()));

    private Task SyncAsync() => InScopeAsync(async sp =>
    {
        await sp.GetRequiredService<IStudyGroupService>().SyncSourcesAsync(Ct);
        return 0;
    });

    [Fact]
    public async Task Member_GetsALockedCopy_ThatFollowsTheOwner_AndCantBeEditedWhereItComesFromTheOwner()
    {
        var (owner, _) = await UserAsync("Owner");
        var (materialId, questionId) = await MaterialAsync(owner);
        var group = await CreateAsync(owner, materialId);
        group.GetProperty("name").GetString().ShouldBe("Німецька: артиклі");
        group.GetProperty("myMaterialId").GetGuid().ShouldBe(materialId);

        var (member, memberId) = await UserAsync("Member");
        var joined = await JsonAsync(await JoinAsync(member, group.GetProperty("inviteToken").GetString()!));
        var copyId = joined.GetProperty("myMaterialId").GetGuid();
        copyId.ShouldNotBe(materialId);
        joined.GetProperty("members").GetArrayLength().ShouldBe(2);

        var copy = await JsonAsync(await member.GetAsync($"/api/materials/{copyId}", Ct));
        copy.GetProperty("isLocked").GetBoolean().ShouldBeTrue();
        copy.GetProperty("isFromGroup").GetBoolean().ShouldBeTrue();

        // The owner's question in the copy can't be changed by the member
        var copiedQuestion = await DbAsync(db => db.Questions.SingleAsync(x => x.MaterialId == copyId, Ct));
        (await member.PatchAsJsonAsync($"/api/materials/{copyId}/questions/{copiedQuestion.Id}", new { title = "Mine" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // The owner changes it; the member's copy follows
        (await owner.PatchAsJsonAsync($"/api/materials/{materialId}/questions/{questionId}", new { title = "Welcher Artikel: Tisch?" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        await SyncAsync();

        (await DbAsync(db => db.Questions.SingleAsync(x => x.Id == copiedQuestion.Id, Ct))).Title.ShouldBe("Welcher Artikel: Tisch?");
        (await DbAsync(db => db.Materials.SingleAsync(x => x.Id == copyId, Ct))).UserId.ShouldBe(memberId);
    }

    [Fact]
    public async Task Outsiders_SeeOnlyTheInvite_NeverTheGroup()
    {
        var (owner, _) = await UserAsync();
        var group = await CreateAsync(owner, (await MaterialAsync(owner)).MaterialId);
        var groupId = group.GetProperty("id").GetGuid();
        var (stranger, _) = await UserAsync("Stranger");

        (await stranger.GetAsync($"/api/groups/{groupId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await stranger.PatchAsJsonAsync($"/api/groups/{groupId}", new { name = "Taken" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var preview = await JsonAsync(await _factory.CreateClientWithoutAuth()
            .PostAsJsonAsync("/api/groups/invites/preview", new { token = group.GetProperty("inviteToken").GetString() }, Ct));
        preview.GetProperty("memberCount").GetInt32().ShouldBe(1);
        preview.GetProperty("materialTitle").GetString().ShouldBe("Німецька: артиклі");
        preview.TryGetProperty("members", out _).ShouldBeFalse();

        (await _factory.CreateClientWithoutAuth().PostAsJsonAsync("/api/groups/invites/preview", new { token = "aaaaaaaaaaaaaaaaaaaaaa" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WithoutANickname_NothingIsCreatedOrJoined()
    {
        var anonymous = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        var (owner, _) = await UserAsync();
        var (materialId, _) = await MaterialAsync(owner);
        var token = (await CreateAsync(owner, materialId)).GetProperty("inviteToken").GetString()!;

        var join = await JoinAsync(anonymous, token);
        join.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeAsync(join)).ShouldBe("nickname_required");

        // Given with the form, it becomes the profile's nickname
        var withName = await anonymous.PostAsJsonAsync("/api/groups/invites/join", new { token, nickname = "  Taras " }, Ct);
        var joined = await JsonAsync(withName);
        joined.GetProperty("members").EnumerateArray().Single(x => x.GetProperty("isYou").GetBoolean())
            .GetProperty("nickname").GetString().ShouldBe("Taras");
        (await anonymous.PostAsJsonAsync("/api/groups/invites/join", new { token = GroupTokenOf(joined), nickname = "http://spam" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static string GroupTokenOf(JsonElement group) => group.GetProperty("inviteToken").GetString()!;

    [Fact]
    public async Task ANewLink_StopsTheOldOne()
    {
        var (owner, _) = await UserAsync();
        var group = await CreateAsync(owner, (await MaterialAsync(owner)).MaterialId);
        var old = group.GetProperty("inviteToken").GetString()!;

        var renewed = await JsonAsync(await owner.PostAsync($"/api/groups/{group.GetProperty("id").GetGuid()}/invite", null, Ct));
        renewed.GetProperty("inviteToken").GetString().ShouldNotBe(old);

        var (member, _) = await UserAsync("Late");
        (await JoinAsync(member, old)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await JoinAsync(member, renewed.GetProperty("inviteToken").GetString()!)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RemovedMember_CantComeBackByTheLink_UntilLetBack_AndKeepsTheirCopy()
    {
        var (owner, _) = await UserAsync();
        var group = await CreateAsync(owner, (await MaterialAsync(owner)).MaterialId);
        var groupId = group.GetProperty("id").GetGuid();
        var token = group.GetProperty("inviteToken").GetString()!;
        var (member, _) = await UserAsync("Member");
        var joined = await JsonAsync(await JoinAsync(member, token));
        var copyId = joined.GetProperty("myMaterialId").GetGuid();
        var memberRow = joined.GetProperty("members").EnumerateArray().Single(x => x.GetProperty("isYou").GetBoolean()).GetProperty("id").GetGuid();

        // Only the owner removes
        (await member.DeleteAsync($"/api/groups/{groupId}/members/{memberRow}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var afterRemoval = await JsonAsync(await owner.DeleteAsync($"/api/groups/{groupId}/members/{memberRow}", Ct));
        afterRemoval.GetProperty("removed").GetArrayLength().ShouldBe(1);

        (await member.GetAsync($"/api/groups/{groupId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var again = await JoinAsync(member, token);
        again.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeAsync(again)).ShouldBe("removed");

        // The copy stays, with its progress, and stops following
        var frozen = await JsonAsync(await member.GetAsync($"/api/materials/{copyId}", Ct));
        frozen.GetProperty("sourceRemoved").GetBoolean().ShouldBeTrue();

        (await owner.PostAsync($"/api/groups/{groupId}/members/{memberRow}/restore", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var back = await JsonAsync(await JoinAsync(member, token));

        // The same copy follows again
        back.GetProperty("myMaterialId").GetGuid().ShouldBe(copyId);
        (await JsonAsync(await member.GetAsync($"/api/materials/{copyId}", Ct))).GetProperty("sourceRemoved").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task TheLastPlace_GoesToOnePersonOnly()
    {
        var (owner, _) = await UserAsync();
        var group = await CreateAsync(owner, (await MaterialAsync(owner)).MaterialId);
        var groupId = group.GetProperty("id").GetGuid();
        await DbAsync(db => db.StudyGroups.Where(x => x.Id == groupId).ExecuteUpdateAsync(s => s.SetProperty(x => x.MaxMembers, 2), Ct));

        var users = new List<HttpClient>();
        for (var i = 0; i < 5; i++) users.Add((await UserAsync($"Racer {i}")).Client);
        var token = group.GetProperty("inviteToken").GetString()!;

        var responses = await Task.WhenAll(users.Select(user => JoinAsync(user, token)));

        responses.Count(x => x.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(x => x.StatusCode == HttpStatusCode.Conflict).ShouldBe(4);
        (await DbAsync(db => db.GroupMembers.CountAsync(x => x.GroupId == groupId && x.LeftAt == null, Ct))).ShouldBe(2);
    }

    [Fact]
    public async Task OwnerLeavingTheirOwnMaterial_EndsTheGroup_AndMembersKeepTheirCopies()
    {
        var (owner, _) = await UserAsync();
        var group = await CreateAsync(owner, (await MaterialAsync(owner)).MaterialId);
        var groupId = group.GetProperty("id").GetGuid();
        var (member, _) = await UserAsync("Member");
        var copyId = (await JsonAsync(await JoinAsync(member, group.GetProperty("inviteToken").GetString()!))).GetProperty("myMaterialId").GetGuid();

        (await owner.PostAsync($"/api/groups/{groupId}/leave", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await member.GetAsync($"/api/groups/{groupId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var copy = await JsonAsync(await member.GetAsync($"/api/materials/{copyId}", Ct));
        copy.GetProperty("sourceRemoved").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task DeletedSource_EndsItsGroups_OnTheNextRun()
    {
        var (owner, _) = await UserAsync();
        var (materialId, _) = await MaterialAsync(owner);
        var group = await CreateAsync(owner, materialId);
        var (member, _) = await UserAsync("Member");
        var copyId = (await JsonAsync(await JoinAsync(member, group.GetProperty("inviteToken").GetString()!))).GetProperty("myMaterialId").GetGuid();

        (await owner.DeleteAsync($"/api/materials/{materialId}", Ct)).IsSuccessStatusCode.ShouldBeTrue();
        await SyncAsync();

        (await DbAsync(db => db.StudyGroups.SingleAsync(x => x.Id == group.GetProperty("id").GetGuid(), Ct))).ArchivedAt.ShouldNotBeNull();
        (await JsonAsync(await member.GetAsync($"/api/materials/{copyId}", Ct))).GetProperty("sourceRemoved").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task ACopyFromAGroup_CantLeadAnotherGroup_NorGoToTheLibrary()
    {
        var (owner, _) = await UserAsync();
        var group = await CreateAsync(owner, (await MaterialAsync(owner)).MaterialId);
        var (member, memberId) = await UserAsync("Member");
        var copyId = (await JsonAsync(await JoinAsync(member, group.GetProperty("inviteToken").GetString()!))).GetProperty("myMaterialId").GetGuid();

        var refused = await member.PostAsJsonAsync("/api/groups", new { materialId = copyId, streakMode = "Individual" }, Ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(refused)).ShouldBe("not_own_material");

        // On a plan that can send to the library, so the copy itself is what is refused
        await _factory.GrantPlanAsync(memberId, Domain.Utility.Subscription.SubscriptionTier.Plus);
        (await member.PostAsJsonAsync("/api/library/requests",
                new { type = "Publish", materialId = copyId, authorNickname = "Member" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ModeChange_StartsTomorrow_AndACollectiveGroupStaysSmall()
    {
        var (owner, _) = await UserAsync();
        var group = await CreateAsync(owner, (await MaterialAsync(owner)).MaterialId);

        var changed = await JsonAsync(await owner.PatchAsJsonAsync($"/api/groups/{group.GetProperty("id").GetGuid()}",
            new { streakMode = "Collective", name = "  Артиклі  разом " }, Ct));

        changed.GetProperty("name").GetString().ShouldBe("Артиклі разом");
        changed.GetProperty("streakMode").GetString().ShouldBe("Individual");
        changed.GetProperty("nextStreakMode").GetString().ShouldBe("Collective");
        DateOnly.Parse(changed.GetProperty("nextStreakModeFrom").GetString()!).ShouldBe(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1));
        changed.GetProperty("maxMembers").GetInt32().ShouldBe(10);
    }

    private static string LibraryPayload(string title) => $$$"""
        {
          "authorNickname": "Studytracker", "language": "de",
          "snapshot": {
            "title": "{{{title}}}",
            "type": "practice",
            "notes": [],
            "questions": [{"title":"Перекладіть","answer":"der Tisch","questionType":"Open","questionDifficulty":"Easy","options":[]}],
            "dictionaries": []
          }
        }
        """;

    [Fact]
    public async Task LibraryGroup_GivesLibraryCopies_AndGoesOnWithAnotherOwner()
    {
        var import = await JsonAsync(await _factory.CreateAdminClient().PostAsync("/api/admin/library/items/import",
            new StringContent(LibraryPayload($"Group {Guid.NewGuid():N}"[..20]), Encoding.UTF8, "application/json"), Ct));
        var itemId = import.GetProperty("item").GetProperty("id").GetGuid();

        var (owner, ownerId) = await UserAsync();
        var start = await JsonAsync(await owner.PostAsync($"/api/library/{itemId}/start", null, Ct));
        var group = await CreateAsync(owner, start.GetProperty("materialId").GetGuid());
        group.GetProperty("isFromLibrary").GetBoolean().ShouldBeTrue();
        var groupId = group.GetProperty("id").GetGuid();

        var (member, memberId) = await UserAsync("Member");
        var copyId = (await JsonAsync(await JoinAsync(member, group.GetProperty("inviteToken").GetString()!))).GetProperty("myMaterialId").GetGuid();
        var copy = await DbAsync(db => db.Materials.SingleAsync(x => x.Id == copyId, Ct));
        copy.ImportedFromLibraryItemId.ShouldBe(itemId);
        copy.SyncSourceType.ShouldBe(SyncSourceType.Library);

        (await owner.PostAsync($"/api/groups/{groupId}/leave", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var after = await JsonAsync(await member.GetAsync($"/api/groups/{groupId}", Ct));
        after.GetProperty("isOwner").GetBoolean().ShouldBeTrue();
        (await DbAsync(db => db.StudyGroups.SingleAsync(x => x.Id == groupId, Ct))).OwnerUserId.ShouldBe(memberId);
        (await DbAsync(db => db.StudyGroups.SingleAsync(x => x.Id == groupId, Ct))).OwnerUserId.ShouldNotBe(ownerId);
        // A library copy keeps following the library after the group
        (await DbAsync(db => db.Materials.SingleAsync(x => x.Id == copyId, Ct))).SyncSourceGoneAt.ShouldBeNull();
    }
}

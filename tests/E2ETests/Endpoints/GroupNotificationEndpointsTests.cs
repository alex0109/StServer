using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.DTOs.Notification;
using Application.Groups;
using Application.Interfaces;
using Application.MaterialHistory;
using Domain.Entities;
using Domain.Utility.Activity;
using Domain.Utility.Notification;
using Domain.Utility.Review;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// What reminders say about groups, from real study in the database: one digest for all groups, the evening
// nudge from a shared streak, Monday's places, and nothing about a group the user left by the time it is sent
public class GroupNotificationEndpointsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    public GroupNotificationEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<(HttpClient Client, Guid UserId)> UserAsync(string nickname)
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

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<AppDbContext, Task<T>> action) => InScopeAsync(sp => action(sp.GetRequiredService<AppDbContext>()));

    private Task<T> NotesAsync<T>(Func<IGroupNotifications, Task<T>> action) => InScopeAsync(sp => action(sp.GetRequiredService<IGroupNotifications>()));

    private Task AnswerAsync(Guid userId, Guid materialId, DateTime at) => DbAsync(async db =>
    {
        db.MaterialActivityEvents.Add(new MaterialActivityEvent
        {
            Id = Guid.NewGuid(), UserId = userId, MaterialId = materialId, Type = MaterialActivityType.QuestionAnswered, OccurredAt = at,
            Payload = JsonSerializer.SerializeToDocument(new AnswerPayload(Guid.NewGuid(), true, 1, 1, ReviewRating.Manual, at), MaterialActivities.Json),
            DedupeKey = $"test:{Guid.NewGuid():N}", CreatedAt = at,
        });
        return await db.SaveChangesAsync(Ct);
    });

    private static DateTime Noon(DateOnly day) => day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);

    private async Task<(Guid GroupId, string Token, Guid MaterialId)> GroupAsync(HttpClient owner, string mode, string title = "Norsk")
    {
        var material = await JsonAsync(await owner.PostAsJsonAsync("/api/materials", new { title, type = "lecture", status = "tolearn" }, Ct), HttpStatusCode.Created);
        var materialId = material.GetProperty("id").GetGuid();
        var group = await JsonAsync(await owner.PostAsJsonAsync("/api/groups", new { materialId, streakMode = mode }, Ct));
        return (group.GetProperty("id").GetGuid(), group.GetProperty("inviteToken").GetString()!, materialId);
    }

    private static async Task<Guid> JoinAsync(HttpClient user, string token) =>
        (await JsonAsync(await user.PostAsJsonAsync("/api/groups/invites/join", new { token }, Ct))).GetProperty("myMaterialId").GetGuid();

    private Task BackdateAsync(Guid groupId, DateTime createdAt, Guid? userId = null, DateTime? joinedAt = null) => DbAsync(async db =>
    {
        await db.StudyGroups.Where(x => x.Id == groupId).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, createdAt), Ct);
        return await db.GroupMembers.Where(x => x.GroupId == groupId && (userId == null || x.UserId == userId))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.JoinedAt, joinedAt ?? createdAt), Ct);
    });

    [Fact]
    public async Task MorningDigest_TellsWhoJoinedYesterday_AndThatTheSharedStreakWentOn()
    {
        var (owner, ownerId) = await UserAsync("Lead");
        var (groupId, token, source) = await GroupAsync(owner, "Collective");
        var (member, memberId) = await UserAsync("Mate");
        await JoinAsync(member, token);

        await BackdateAsync(groupId, DateTime.UtcNow.AddDays(-3));
        await BackdateAsync(groupId, DateTime.UtcNow.AddDays(-3), memberId, Noon(Today.AddDays(-1)));
        // Yesterday only the owner was expected, and studied
        await AnswerAsync(ownerId, source, Noon(Today.AddDays(-1)));
        await InScopeAsync(async sp => { await sp.GetRequiredService<IStudyGroupService>().CloseDaysAsync(Ct); return 0; });

        var digest = await NotesAsync(x => x.DigestAsync(ownerId));

        var item = digest!.Groups.Single(x => x.GroupId == groupId);
        item.Joined.ShouldBe(["Mate"]);
        item.GroupStreakKept.ShouldBe(true);
        item.GroupStreak.ShouldBe(1);

        // The newcomer is told nothing about themselves joining
        (await NotesAsync(x => x.DigestAsync(memberId)))?.Groups.SingleOrDefault(x => x.GroupId == groupId)?.Joined.ShouldBeEmpty();
    }

    [Fact]
    public async Task Evening_TheGroupWaitsForWhoeverHasntStudiedYet()
    {
        var (owner, ownerId) = await UserAsync("Slow");
        var (groupId, token, _) = await GroupAsync(owner, "Collective");
        var (member, memberId) = await UserAsync("Fast");
        var copy = await JoinAsync(member, token);
        await BackdateAsync(groupId, DateTime.UtcNow.AddDays(-3));

        await AnswerAsync(memberId, copy, DateTime.UtcNow.AddSeconds(-5));

        var waiting = (await NotesAsync(x => x.WaitingAsync(ownerId))).Single(x => x.GroupId == groupId);
        waiting.Active.ShouldBe(1);
        waiting.Expected.ShouldBe(2);
        (await NotesAsync(x => x.WaitingAsync(memberId))).ShouldNotContain(x => x.GroupId == groupId);
    }

    [Fact]
    public async Task Monday_EveryoneLearnsTheirPlaceLastWeek_AndWhoWasFirst()
    {
        var (owner, ownerId) = await UserAsync("Winner");
        var (groupId, token, source) = await GroupAsync(owner, "Individual");
        var (member, memberId) = await UserAsync("Second");
        var copy = await JoinAsync(member, token);

        var lastMonday = GroupScoring.WeekStart(Today).AddDays(-7);
        await AnswerAsync(ownerId, source, Noon(lastMonday.AddDays(1)));
        await AnswerAsync(ownerId, source, Noon(lastMonday.AddDays(2)));
        await AnswerAsync(memberId, copy, Noon(lastMonday.AddDays(3)));

        var mine = (await NotesAsync(x => x.WeeklyAsync(memberId)))!.Groups.Single(x => x.GroupId == groupId);
        mine.Rank.ShouldBe(2);
        mine.Leader.ShouldBe("Winner");
        mine.Points.ShouldBe(11);

        var theirs = (await NotesAsync(x => x.WeeklyAsync(ownerId)))!.Groups.Single(x => x.GroupId == groupId);
        theirs.Rank.ShouldBe(1);
        theirs.Leader.ShouldBeNull();
    }

    private async Task<long> ConnectTelegramAsync(Guid userId)
    {
        var chatId = Random.Shared.NextInt64(10_000_000, 9_000_000_000);
        await DbAsync(async db =>
        {
            db.TelegramLinks.Add(new TelegramLink { UserId = userId, ChatId = chatId, LinkedAt = DateTime.UtcNow });
            return await db.SaveChangesAsync(Ct);
        });
        return chatId;
    }

    [Fact]
    public async Task ADigestAboutAGroupLeftSince_IsNotSent()
    {
        var (owner, _) = await UserAsync("Host");
        var (groupId, token, _) = await GroupAsync(owner, "Individual");
        var (member, memberId) = await UserAsync("Leaver");
        await JoinAsync(member, token);
        var chatId = await ConnectTelegramAsync(memberId);

        var id = Guid.NewGuid();
        await DbAsync(async db =>
        {
            db.UserNotifications.Add(new UserNotification
            {
                Id = id, UserId = memberId, Type = NotificationType.GroupDigest, PeriodKey = Today.ToString("yyyy-MM-dd"),
                Data = JsonSerializer.SerializeToDocument(new GroupDigestData([new GroupDigestItem(groupId, "Host's", ["Someone"], null, null, null, null)]),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                CreatedAt = DateTime.UtcNow, TelegramQueuedAt = DateTime.UtcNow,
            });
            return await db.SaveChangesAsync(Ct);
        });

        (await member.PostAsync($"/api/groups/{groupId}/leave", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await InScopeAsync(async sp => await sp.GetRequiredService<ITelegramDeliveryService>().DeliverAsync(Ct));

        _factory.Services.GetRequiredService<FakeTelegramClient>().SentTo(chatId).ShouldBeEmpty();
        (await DbAsync(db => db.UserNotifications.SingleAsync(x => x.Id == id, Ct))).TelegramFailedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task StreakCommand_ShowsTheGroups()
    {
        var (owner, ownerId) = await UserAsync("Bot user");
        await GroupAsync(owner, "Collective", "Spansk");
        var chatId = await ConnectTelegramAsync(ownerId);

        var update = JsonSerializer.Serialize(new
        {
            update_id = Random.Shared.NextInt64(100_000_000, 900_000_000),
            message = new { message_id = 1, from = new { id = chatId }, chat = new { id = chatId, type = "private" }, text = "/streak" },
        });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook") { Content = new StringContent(update, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Telegram-Bot-Api-Secret-Token", FakeTelegramClient.Secret);
        (await _factory.CreateClient().SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        _factory.Services.GetRequiredService<FakeTelegramClient>().SentTo(chatId).Single().Text.ShouldContain("Spansk");
    }
}

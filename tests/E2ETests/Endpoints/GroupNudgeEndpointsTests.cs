using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Interfaces;
using Application.MaterialHistory;
using Domain.Entities;
using Domain.Utility.Activity;
using Domain.Utility.Review;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Nudges: a fixed phrase, once a day per pair, only to someone who hasn't studied and still allows them
public class GroupNudgeEndpointsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public GroupNudgeEndpointsTests(ApiFactory factory)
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

    private async Task<T> DbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).TryGetProperty("code", out var code) ? code.GetString() : null;

    // An owner and a member who hasn't studied today
    private async Task<(HttpClient Owner, HttpClient Member, Guid MemberUserId, Guid GroupId, Guid MemberRow, Guid MemberCopy)> PairAsync(string member = "Sleepy")
    {
        var (owner, _) = await UserAsync("Coach");
        var material = await JsonAsync(await owner.PostAsJsonAsync("/api/materials", new { title = "Dansk", type = "lecture", status = "tolearn" }, Ct), HttpStatusCode.Created);
        var group = await JsonAsync(await owner.PostAsJsonAsync("/api/groups", new { materialId = material.GetProperty("id").GetGuid(), streakMode = "Individual" }, Ct));
        var (client, userId) = await UserAsync(member);
        var joined = await JsonAsync(await client.PostAsJsonAsync("/api/groups/invites/join", new { token = group.GetProperty("inviteToken").GetString() }, Ct));
        var row = joined.GetProperty("members").EnumerateArray().Single(x => x.GetProperty("isYou").GetBoolean()).GetProperty("id").GetGuid();
        return (owner, client, userId, group.GetProperty("id").GetGuid(), row, joined.GetProperty("myMaterialId").GetGuid());
    }

    private static Task<HttpResponseMessage> NudgeAsync(HttpClient from, Guid groupId, Guid memberRow, string phrase = "NotYet") =>
        from.PostAsJsonAsync($"/api/groups/{groupId}/members/{memberRow}/nudge", new { phrase }, Ct);

    private static JsonElement Row(JsonElement group, Guid id) =>
        group.GetProperty("members").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id);

    [Fact]
    public async Task ANudge_ReachesTheMember_OnceADay()
    {
        var (owner, member, _, groupId, row, _) = await PairAsync();

        var before = await JsonAsync(await owner.GetAsync($"/api/groups/{groupId}", Ct));
        Row(before, row).GetProperty("canNudge").GetBoolean().ShouldBeTrue();

        var after = await JsonAsync(await NudgeAsync(owner, groupId, row, "GroupWaits"));
        Row(after, row).GetProperty("canNudge").GetBoolean().ShouldBeFalse();

        var again = await NudgeAsync(owner, groupId, row);
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(again)).ShouldBe("already_nudged");

        var feed = await JsonAsync(await member.GetAsync("/api/notifications", Ct));
        var nudge = feed.GetProperty("notifications").EnumerateArray().Single(x => x.GetProperty("type").GetString() == "Nudge");
        nudge.GetProperty("data").GetProperty("from").GetString().ShouldBe("Coach");
        nudge.GetProperty("data").GetProperty("phrase").GetString().ShouldBe("GroupWaits");
    }

    [Fact]
    public async Task TwoAtOnce_OnlyOneGoes()
    {
        var (owner, _, memberId, groupId, row, _) = await PairAsync("Twice");

        var responses = await Task.WhenAll(NudgeAsync(owner, groupId, row), NudgeAsync(owner, groupId, row));

        responses.Count(x => x.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        (await DbAsync(db => db.GroupNudges.CountAsync(x => x.ToUserId == memberId, Ct))).ShouldBe(1);
    }

    [Fact]
    public async Task SomeoneWhoStudied_OrTurnedThemOff_IsNotNudged()
    {
        var (owner, member, memberId, groupId, row, copy) = await PairAsync("Busy");
        await DbAsync(async db =>
        {
            var now = DateTime.UtcNow.AddSeconds(-5);
            db.MaterialActivityEvents.Add(new MaterialActivityEvent
            {
                Id = Guid.NewGuid(), UserId = memberId, MaterialId = copy, Type = MaterialActivityType.QuestionAnswered, OccurredAt = now,
                Payload = JsonSerializer.SerializeToDocument(new AnswerPayload(Guid.NewGuid(), true, 1, 1, ReviewRating.Manual, now), MaterialActivities.Json),
                DedupeKey = $"test:{Guid.NewGuid():N}", CreatedAt = now,
            });
            return await db.SaveChangesAsync(Ct);
        });

        var studied = await NudgeAsync(owner, groupId, row);
        studied.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(studied)).ShouldBe("already_studied");

        var (owner2, member2, _, groupId2, row2, _) = await PairAsync("Private");
        (await member2.PutAsJsonAsync("/api/notifications/settings", new { allowNudges = false }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        Row(await JsonAsync(await owner2.GetAsync($"/api/groups/{groupId2}", Ct)), row2).GetProperty("canNudge").GetBoolean().ShouldBeFalse();
        var off = await NudgeAsync(owner2, groupId2, row2);
        off.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(off)).ShouldBe("nudges_off");
    }

    [Fact]
    public async Task NotOneself_NorFromOutsideTheGroup()
    {
        var (_, member, _, groupId, row, _) = await PairAsync("Self");
        (await NudgeAsync(member, groupId, row)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var (stranger, _) = await UserAsync("Stranger");
        (await NudgeAsync(stranger, groupId, row)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task InTelegram_TheNudgeHasAButtonToStopThem()
    {
        var (owner, member, memberId, groupId, row, _) = await PairAsync("Chatty");
        var chatId = Random.Shared.NextInt64(10_000_000, 9_000_000_000);
        await DbAsync(async db =>
        {
            db.TelegramLinks.Add(new TelegramLink { UserId = memberId, ChatId = chatId, LinkedAt = DateTime.UtcNow });
            return await db.SaveChangesAsync(Ct);
        });

        await JsonAsync(await NudgeAsync(owner, groupId, row, "FiveMinutes"));
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ITelegramDeliveryService>().DeliverAsync(Ct);

        var telegram = _factory.Services.GetRequiredService<FakeTelegramClient>();
        var message = telegram.SentTo(chatId).Single();
        message.Text.ShouldContain("Coach");
        var stop = message.Buttons.Single(x => x.CallbackData is not null).CallbackData!;

        var update = JsonSerializer.Serialize(new
        {
            update_id = Random.Shared.NextInt64(100_000_000, 900_000_000),
            callback_query = new { id = "cb", data = stop, from = new { id = chatId }, message = new { chat = new { id = chatId, type = "private" } } },
        });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook") { Content = new StringContent(update, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Telegram-Bot-Api-Secret-Token", FakeTelegramClient.Secret);
        (await _factory.CreateClient().SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await JsonAsync(await member.GetAsync("/api/notifications/settings", Ct))).GetProperty("allowNudges").GetBoolean().ShouldBeFalse();
    }
}

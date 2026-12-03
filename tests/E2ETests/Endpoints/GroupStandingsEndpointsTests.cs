using System.Net;
using System.Net.Http.Json;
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

// What a group shows about its members: ranking by this week's points, nobody's accuracy but one's own,
// and the group's streak from days written once when they end
public class GroupStandingsEndpointsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public GroupStandingsEndpointsTests(ApiFactory factory)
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

    private async Task CloseDaysAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IStudyGroupService>().CloseDaysAsync(Ct);
    }

    // An answer as the app records it
    private Task AnswerAsync(Guid userId, Guid materialId, DateTime at, bool correct, Guid? item = null) => DbAsync(async db =>
    {
        db.MaterialActivityEvents.Add(new MaterialActivityEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            MaterialId = materialId,
            Type = MaterialActivityType.QuestionAnswered,
            OccurredAt = at,
            Payload = JsonSerializer.SerializeToDocument(
                new AnswerPayload(item ?? Guid.NewGuid(), correct, correct ? 1 : 0, 1, ReviewRating.Manual, at), MaterialActivities.Json),
            DedupeKey = $"test:{Guid.NewGuid():N}",
            CreatedAt = at,
        });
        return await db.SaveChangesAsync(Ct);
    });

    private static async Task<(Guid GroupId, string Token, Guid MaterialId)> GroupAsync(HttpClient owner, string mode)
    {
        var material = await JsonAsync(await owner.PostAsJsonAsync("/api/materials",
            new { title = "Norsk: verb", type = "lecture", status = "tolearn" }, Ct), HttpStatusCode.Created);
        var materialId = material.GetProperty("id").GetGuid();
        var group = await JsonAsync(await owner.PostAsJsonAsync("/api/groups", new { materialId, streakMode = mode }, Ct));
        return (group.GetProperty("id").GetGuid(), group.GetProperty("inviteToken").GetString()!, materialId);
    }

    private static async Task<Guid> JoinAsync(HttpClient user, string token) =>
        (await JsonAsync(await user.PostAsJsonAsync("/api/groups/invites/join", new { token }, Ct))).GetProperty("myMaterialId").GetGuid();

    private static JsonElement Row(JsonElement group, string nickname) =>
        group.GetProperty("members").EnumerateArray().Single(x => x.GetProperty("nickname").GetString() == nickname);

    [Fact]
    public async Task Ranking_FollowsThisWeeksPoints_AndAccuracyIsOnlyEverOnesOwn()
    {
        var (owner, _) = await UserAsync("Owner");
        var (groupId, token, _) = await GroupAsync(owner, "Individual");
        var (anna, annaId) = await UserAsync("Anna");
        var (bo, boId) = await UserAsync("Bo");
        var annaCopy = await JoinAsync(anna, token);
        var boCopy = await JoinAsync(bo, token);

        // Seconds apart, so a run right after midnight keeps them on one day
        var now = DateTime.UtcNow;
        var repeated = Guid.NewGuid();
        await AnswerAsync(annaId, annaCopy, now.AddSeconds(-50), true);
        await AnswerAsync(annaId, annaCopy, now.AddSeconds(-40), true);
        // The same question again: no second point
        await AnswerAsync(annaId, annaCopy, now.AddSeconds(-30), false, repeated);
        await AnswerAsync(annaId, annaCopy, now.AddSeconds(-20), true, repeated);
        await AnswerAsync(boId, boCopy, now.AddSeconds(-10), false);

        var seenByAnna = await JsonAsync(await anna.GetAsync($"/api/groups/{groupId}", Ct));
        var names = seenByAnna.GetProperty("members").EnumerateArray().Select(x => x.GetProperty("nickname").GetString()).ToList();
        names.ShouldBe(["Anna", "Bo", "Owner"]);

        var annaRow = Row(seenByAnna, "Anna");
        annaRow.GetProperty("rank").GetInt32().ShouldBe(1);
        annaRow.GetProperty("weekPoints").GetInt32().ShouldBe(12);
        annaRow.GetProperty("studiedToday").GetBoolean().ShouldBeTrue();
        annaRow.GetProperty("streak").GetInt32().ShouldBe(1);
        annaRow.GetProperty("accuracy").GetDouble().ShouldBe(66.7);

        Row(seenByAnna, "Bo").GetProperty("weekPoints").GetInt32().ShouldBe(10);
        Row(seenByAnna, "Bo").GetProperty("accuracy").ValueKind.ShouldBe(JsonValueKind.Null);
        Row(seenByAnna, "Owner").GetProperty("studiedToday").GetBoolean().ShouldBeFalse();

        var seenByBo = await JsonAsync(await bo.GetAsync($"/api/groups/{groupId}", Ct));
        Row(seenByBo, "Bo").GetProperty("accuracy").GetDouble().ShouldBe(0);
        Row(seenByBo, "Anna").GetProperty("accuracy").ValueKind.ShouldBe(JsonValueKind.Null);

        // The list for "Today" says the same about the user
        var mine = (await JsonAsync(await anna.GetAsync("/api/groups", Ct))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == groupId);
        mine.GetProperty("studiedToday").GetBoolean().ShouldBeTrue();
        mine.GetProperty("myRank").GetInt32().ShouldBe(1);
        mine.GetProperty("collective").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task GroupStreak_ComesFromDaysWrittenOnce_AndCountsTodayWhenEveryoneStudied()
    {
        var (owner, ownerId) = await UserAsync("Lead");
        var (groupId, token, source) = await GroupAsync(owner, "Collective");
        var (member, memberId) = await UserAsync("Mate");
        var copy = await JoinAsync(member, token);

        // The group and both members from three days ago, all in UTC
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var threeDaysAgo = DateTime.UtcNow.AddDays(-3);
        await DbAsync(db => db.StudyGroups.Where(x => x.Id == groupId).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, threeDaysAgo), Ct));
        await DbAsync(db => db.GroupMembers.Where(x => x.GroupId == groupId).ExecuteUpdateAsync(s => s.SetProperty(x => x.JoinedAt, threeDaysAgo), Ct));

        DateTime Noon(DateOnly day) => day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
        // Two days ago only the owner studied; yesterday both did
        await AnswerAsync(ownerId, source, Noon(today.AddDays(-2)), true);
        await AnswerAsync(ownerId, source, Noon(today.AddDays(-1)), true);
        await AnswerAsync(memberId, copy, Noon(today.AddDays(-1)), true);

        await CloseDaysAsync();

        var days = await DbAsync(db => db.GroupDays.Where(x => x.GroupId == groupId).OrderBy(x => x.LocalDate).ToListAsync(Ct));
        days.Single(x => x.LocalDate == today.AddDays(-2)).Kept.ShouldBeFalse();
        days.Single(x => x.LocalDate == today.AddDays(-1)).Kept.ShouldBeTrue();
        days.ShouldNotContain(x => x.LocalDate == today);

        var group = await JsonAsync(await member.GetAsync($"/api/groups/{groupId}", Ct));
        group.GetProperty("collective").GetProperty("streak").GetInt32().ShouldBe(1);
        group.GetProperty("collective").GetProperty("expectedToday").GetInt32().ShouldBe(2);
        group.GetProperty("collective").GetProperty("activeToday").GetInt32().ShouldBe(0);

        // Both study today: the streak counts today at once
        await AnswerAsync(ownerId, source, DateTime.UtcNow.AddSeconds(-5), true);
        await AnswerAsync(memberId, copy, DateTime.UtcNow.AddSeconds(-5), true);
        group = await JsonAsync(await member.GetAsync($"/api/groups/{groupId}", Ct));
        group.GetProperty("collective").GetProperty("streak").GetInt32().ShouldBe(2);
        group.GetProperty("collective").GetProperty("activeToday").GetInt32().ShouldBe(2);

        // A late answer for a finished day changes nothing: the day was written once
        await AnswerAsync(memberId, copy, Noon(today.AddDays(-2)), true);
        await CloseDaysAsync();
        (await DbAsync(db => db.GroupDays.CountAsync(x => x.GroupId == groupId, Ct))).ShouldBe(days.Count);
        (await DbAsync(db => db.GroupDays.SingleAsync(x => x.GroupId == groupId && x.LocalDate == today.AddDays(-2), Ct))).Kept.ShouldBeFalse();
    }

    [Fact]
    public async Task AModeChosenForTomorrow_StartsWhenItsDayComes()
    {
        var (owner, _) = await UserAsync("Switcher");
        var (groupId, _, _) = await GroupAsync(owner, "Individual");
        (await owner.PatchAsJsonAsync($"/api/groups/{groupId}", new { streakMode = "Collective" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var before = await JsonAsync(await owner.GetAsync($"/api/groups/{groupId}", Ct));
        before.GetProperty("streakMode").GetString().ShouldBe("Individual");
        before.GetProperty("collective").ValueKind.ShouldBe(JsonValueKind.Null);

        // Its day has come
        await DbAsync(db => db.StudyGroups.Where(x => x.Id == groupId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextStreakModeFrom, DateOnly.FromDateTime(DateTime.UtcNow)), Ct));

        var after = await JsonAsync(await owner.GetAsync($"/api/groups/{groupId}", Ct));
        after.GetProperty("streakMode").GetString().ShouldBe("Collective");
        after.GetProperty("nextStreakMode").ValueKind.ShouldBe(JsonValueKind.Null);
        after.GetProperty("collective").GetProperty("streak").GetInt32().ShouldBe(0);

        await CloseDaysAsync();
        (await DbAsync(db => db.StudyGroups.SingleAsync(x => x.Id == groupId, Ct))).NextStreakMode.ShouldBeNull();
    }
}

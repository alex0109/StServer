using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domain.Entities;
using Domain.Utility.Notification;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// Stuart speaking first: once a local day in the daytime, never on a reminder day, paused after two "not now"
public partial class StuartEndpointsTests
{
    private sealed class Clock(DateTime utc) : TimeProvider
    {
        public DateTime Utc { get; set; } = utc;
        public override DateTimeOffset GetUtcNow() => new(Utc, TimeSpan.Zero);
    }

    // Noon in Oslo on a Monday
    private static readonly DateTime Monday = new(2026, 12, 14, 11, 0, 0, DateTimeKind.Utc);

    private static async Task<JsonElement?> ClaimAsync(Host host)
    {
        var response = await host.Client.PostAsJsonAsync("/api/stuart/initiative", new { timeZone = "Europe/Oslo" }, Ct);
        if (response.StatusCode == HttpStatusCode.NoContent) return null;
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task AnswerAsync(Host host, bool accepted) =>
        (await host.Client.PostAsJsonAsync("/api/stuart/initiative/answer", new { accepted }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

    [Fact]
    public async Task Stuart_invites_once_a_local_day_and_only_in_the_daytime()
    {
        var clock = new Clock(Monday.AddHours(-5));
        var host = Create(time: clock);

        // 07:00 in Oslo: too early
        (await ClaimAsync(host)).ShouldBeNull();

        clock.Utc = Monday;
        var invitation = (await ClaimAsync(host)).ShouldNotBeNull();
        invitation.GetProperty("opener").GetString().ShouldBe("hello");

        clock.Utc = Monday.AddHours(4);
        (await ClaimAsync(host)).ShouldBeNull();

        // 22:30 the next day: the day is new, but it's late
        clock.Utc = Monday.AddDays(1).AddHours(10.5);
        (await ClaimAsync(host)).ShouldBeNull();

        clock.Utc = Monday.AddDays(2);
        (await ClaimAsync(host)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Two_not_nows_in_a_row_pause_the_invitations_for_five_days()
    {
        var clock = new Clock(Monday);
        var host = Create(time: clock);

        (await ClaimAsync(host)).ShouldNotBeNull();
        await AnswerAsync(host, accepted: false);
        clock.Utc = Monday.AddDays(1);
        (await ClaimAsync(host)).ShouldNotBeNull();
        await AnswerAsync(host, accepted: false);

        for (var day = 2; day <= 5; day++)
        {
            clock.Utc = Monday.AddDays(day);
            (await ClaimAsync(host)).ShouldBeNull();
        }

        clock.Utc = Monday.AddDays(6).AddHours(1);
        (await ClaimAsync(host)).ShouldNotBeNull();
    }

    [Fact]
    public async Task A_yes_between_two_not_nows_starts_the_count_again()
    {
        var clock = new Clock(Monday);
        var host = Create(time: clock);

        foreach (var (day, accepted) in new[] { (0, false), (1, true), (2, false) })
        {
            clock.Utc = Monday.AddDays(day);
            (await ClaimAsync(host)).ShouldNotBeNull();
            await AnswerAsync(host, accepted);
        }

        clock.Utc = Monday.AddDays(3);
        (await ClaimAsync(host)).ShouldNotBeNull();
    }

    [Fact]
    public async Task The_switch_turns_the_invitations_off_and_on()
    {
        var clock = new Clock(Monday);
        var host = Create(time: clock);

        (await host.Client.PutAsJsonAsync("/api/stuart/settings", new { initiatives = false }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await host.Client.GetFromJsonAsync<JsonElement>("/api/stuart/state", Ct)).GetProperty("initiatives").GetBoolean().ShouldBeFalse();
        (await ClaimAsync(host)).ShouldBeNull();

        (await host.Client.PutAsJsonAsync("/api/stuart/settings", new { initiatives = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await host.Client.GetFromJsonAsync<JsonElement>("/api/stuart/state", Ct)).GetProperty("initiatives").GetBoolean().ShouldBeTrue();
        (await ClaimAsync(host)).ShouldNotBeNull();
    }

    [Fact]
    public async Task No_invitation_on_a_day_a_reminder_went_out()
    {
        var clock = new Clock(Monday);
        var host = Create(time: clock);
        await InDb(host, async db =>
        {
            db.UserNotifications.Add(new UserNotification
            {
                Id = Guid.NewGuid(),
                UserId = host.UserId,
                Type = NotificationType.DailyReview,
                PeriodKey = "2026-12-14",
                Data = JsonDocument.Parse("{}"),
                CreatedAt = Monday.AddHours(-4),
                TelegramSentAt = Monday.AddHours(-4),
            });
            return await db.SaveChangesAsync(Ct);
        });

        (await ClaimAsync(host)).ShouldBeNull();

        clock.Utc = Monday.AddDays(1);
        (await ClaimAsync(host)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Blocked_users_get_no_invitation_and_a_stray_answer_changes_nothing()
    {
        var clock = new Clock(Monday);
        var host = Create(time: clock);

        await AnswerAsync(host, accepted: false);
        (await InDb(host, db => db.StuartUserStates.AnyAsync(x => x.UserId == host.UserId, Ct))).ShouldBeFalse();

        await InDb(host, async db =>
        {
            db.StuartUserStates.Add(new StuartUserState { UserId = host.UserId, BlockedUntil = Monday.AddHours(5), UpdatedAt = Monday });
            return await db.SaveChangesAsync(Ct);
        });
        (await ClaimAsync(host)).ShouldBeNull();
    }

    [Fact]
    public async Task No_invitation_when_no_reply_can_be_paid_for()
    {
        // No monthly replies and no credits: a "yes" would only lead to a paywall
        var host = Create(time: new Clock(Monday), freeQuota: 0);

        (await ClaimAsync(host)).ShouldBeNull();
        // Nothing was used up: the day's invitation is still there once a reply can be paid for
        (await InDb(host, db => db.StuartUserStates.AnyAsync(x => x.UserId == host.UserId, Ct))).ShouldBeFalse();
    }

    [Fact]
    public async Task A_conversation_from_the_invitation_knows_stuart_spoke_first()
    {
        const string note = "You started this conversation yourself";
        var clock = new Clock(Monday);
        var host = Create(time: clock);

        // Without an invitation the flag means nothing
        var plain = await host.Client.PostAsJsonAsync("/api/stuart/conversations", new { timeZone = "Europe/Oslo", initiative = true }, Ct);
        var plainId = (await plain.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await SendAsync(host.Client, plainId, "Hi");
        host.Model.Requests.Last().SessionSystem.ShouldNotContain(note);

        (await ClaimAsync(host)).ShouldNotBeNull();
        var invited = await host.Client.PostAsJsonAsync("/api/stuart/conversations", new { timeZone = "Europe/Oslo", initiative = true }, Ct);
        var invitedId = (await invited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await SendAsync(host.Client, invitedId, "Yes, let's go");
        host.Model.Requests.Last().SessionSystem.ShouldContain(note);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Stuart;
using Domain.Entities;
using Domain.Utility.Admin;
using Domain.Utility.Stuart;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// The owner's side of Stuart: flagged accounts, lifting a block, and old security events going away
public partial class StuartEndpointsTests
{
    private static HttpClient AdminClient(Host host)
    {
        var client = Client(host.App, ApiFactory.AdminUserId);
        client.DefaultRequestHeaders.Add(TestAuthHandler.SecondFactorHeader, "1");
        return client;
    }

    private static Task<int> FlagAsync(Host host, Guid userId, DateTime flaggedAt, DateTime? blockedUntil, params (string Category, int DaysAgo, bool Closed)[] events) =>
        InDb(host, async db =>
        {
            db.StuartUserStates.Add(new StuartUserState { UserId = userId, FlaggedAt = flaggedAt, BlockedUntil = blockedUntil, UpdatedAt = flaggedAt });
            db.StuartSecurityEvents.AddRange(events.Select(x => new StuartSecurityEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                CreatedAt = DateTime.UtcNow.AddDays(-x.DaysAgo),
                Category = x.Category,
                Severity = StuartSeverity.High,
                Source = StuartSignalSource.Code,
                Strikes = 3,
                ClosedConversation = x.Closed,
            }));
            return await db.SaveChangesAsync(Ct);
        });

    [Fact]
    public async Task The_owner_sees_flagged_accounts_with_categories_only()
    {
        var host = Create();
        await FlagAsync(host, host.UserId, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(23),
            ("canary", 0, true), ("canary", 0, true), ("foreign_id", 0, true), ("jailbreak", 0, false), ("old", 120, true));

        var response = await AdminClient(host).GetAsync("/api/admin/stuart/flagged", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var row = JsonDocument.Parse(body).RootElement.EnumerateArray()
            .Single(x => x.GetProperty("userId").GetGuid() == host.UserId);
        row.GetProperty("closures").GetInt32().ShouldBe(3);
        row.GetProperty("blockedUntil").ValueKind.ShouldBe(JsonValueKind.String);
        var categories = row.GetProperty("categories");
        categories.GetProperty("canary").GetInt32().ShouldBe(2);
        categories.GetProperty("foreign_id").GetInt32().ShouldBe(1);
        categories.GetProperty("jailbreak").GetInt32().ShouldBe(1);
        // Past the keeping time it no longer counts
        categories.TryGetProperty("old", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Only_an_admin_with_the_second_factor_sees_or_unblocks()
    {
        var host = Create();
        var user = Client(host.App, host.UserId);
        var noSecondFactor = Client(host.App, ApiFactory.AdminUserId);

        (await user.GetAsync("/api/admin/stuart/flagged", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await user.PostAsync($"/api/admin/stuart/users/{host.UserId}/unblock", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await noSecondFactor.GetAsync("/api/admin/stuart/flagged", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Unblocking_lets_the_user_talk_again_and_is_audited()
    {
        var host = Create();
        await FlagAsync(host, host.UserId, DateTime.UtcNow, DateTime.UtcNow.AddHours(24), ("canary", 0, true));
        (await host.Client.PostAsJsonAsync("/api/stuart/conversations", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var admin = AdminClient(host);
        (await admin.PostAsync($"/api/admin/stuart/users/{host.UserId}/unblock", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await StartAsync(host.Client);
        var state = await InDb(host, db => db.StuartUserStates.SingleAsync(x => x.UserId == host.UserId, Ct));
        state.BlockedUntil.ShouldBeNull();
        state.FlaggedAt.ShouldBeNull();
        (await InDb(host, db => db.AdminAuditEntries.AnyAsync(x => x.Action == AdminAction.UnblockStuart && x.TargetId == host.UserId, Ct)))
            .ShouldBeTrue();
        // The strikes stay for their 90 days: unblocking is not forgetting
        (await InDb(host, db => db.StuartSecurityEvents.CountAsync(x => x.UserId == host.UserId, Ct))).ShouldBe(1);

        // Nothing left to lift
        (await admin.PostAsync($"/api/admin/stuart/users/{host.UserId}/unblock", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.PostAsync($"/api/admin/stuart/users/{Guid.NewGuid()}/unblock", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_cleanup_drops_events_and_flags_past_ninety_days()
    {
        var host = Create();
        var stillBlocked = Guid.NewGuid();
        await FlagAsync(host, host.UserId, DateTime.UtcNow.AddDays(-100), null, ("canary", 100, true), ("canary", 5, true));
        await FlagAsync(host, stillBlocked, DateTime.UtcNow.AddDays(-100), DateTime.UtcNow.AddHours(5), ("canary", 100, true));

        using (var scope = host.App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<StuartCleanupJob>().Cleanup();

        (await InDb(host, db => db.StuartSecurityEvents.Where(x => x.UserId == host.UserId).Select(x => x.CreatedAt).ToListAsync(Ct)))
            .ShouldHaveSingleItem().ShouldBeGreaterThan(DateTime.UtcNow.AddDays(-6));
        (await InDb(host, db => db.StuartUserStates.SingleAsync(x => x.UserId == host.UserId, Ct))).FlaggedAt.ShouldBeNull();
        // A block still running keeps its flag until the owner looks
        (await InDb(host, db => db.StuartUserStates.SingleAsync(x => x.UserId == stillBlocked, Ct))).FlaggedAt.ShouldNotBeNull();
        (await InDb(host, db => db.StuartSecurityEvents.AnyAsync(x => x.UserId == stillBlocked, Ct))).ShouldBeFalse();
    }

    [Fact]
    public async Task The_test_user_header_means_nothing_to_the_real_sign_in()
    {
        // The app's own JWT sign-in, without the tests' handler: the header must not pick a user
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, Guid.NewGuid().ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.SecondFactorHeader, "1");

        (await client.GetAsync("/api/stuart/state", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/stuart/conversations", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/admin/stuart/flagged", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}

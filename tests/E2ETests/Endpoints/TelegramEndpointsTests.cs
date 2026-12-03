using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.DTOs.Notification;
using Application.Interfaces;
using Application.Telegram;
using Domain.Entities;
using Domain.Utility.Notification;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// The bot end to end: a link made in the app, /start in a chat, commands, the webhook's guard and the sender
public class TelegramEndpointsTests : IClassFixture<ApiFactory>
{
    private const string WebhookUrl = "/api/telegram/webhook";

    private static long _nextUpdate = Random.Shared.NextInt64(1_000_000, 9_000_000);

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public TelegramEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private FakeTelegramClient Telegram => _factory.Services.GetRequiredService<FakeTelegramClient>();

    private static long NewChat() => Random.Shared.NextInt64(10_000_000, 9_000_000_000);

    private static string Message(long chatId, string text, long? updateId = null) => JsonSerializer.Serialize(new
    {
        update_id = updateId ?? Interlocked.Increment(ref _nextUpdate),
        message = new
        {
            message_id = 1,
            from = new { id = chatId, language_code = "uk" },
            chat = new { id = chatId, type = "private" },
            text,
        },
    });

    private static string Callback(long chatId, string data) => JsonSerializer.Serialize(new
    {
        update_id = Interlocked.Increment(ref _nextUpdate),
        callback_query = new
        {
            id = "cb",
            data,
            from = new { id = chatId },
            message = new { chat = new { id = chatId, type = "private" } },
        },
    });

    private async Task<HttpResponseMessage> PostUpdateAsync(string update, string? secret = FakeTelegramClient.Secret)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, WebhookUrl)
        {
            Content = new StringContent(update, Encoding.UTF8, "application/json"),
        };
        if (secret is not null) request.Headers.Add("X-Telegram-Bot-Api-Secret-Token", secret);
        // The same host as the rest of the test, so its fake Telegram sees the replies; no user header
        return await _factory.CreateClient().SendAsync(request, Ct);
    }

    // What the app hands the user: the token is the part after "start="
    private static async Task<string> LinkTokenAsync(HttpClient user)
    {
        var response = await user.PostAsync("/api/telegram/link", null, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var url = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("url").GetString()!;
        url.ShouldStartWith("https://t.me/studytracker_test_bot?start=");
        return url[(url.IndexOf("start=", StringComparison.Ordinal) + 6)..];
    }

    private async Task<(HttpClient User, Guid UserId, long ChatId)> ConnectedAsync()
    {
        var userId = Guid.NewGuid();
        var user = _factory.CreateAuthenticatedClient(userId);
        var chatId = NewChat();
        (await PostUpdateAsync(Message(chatId, $"/start {await LinkTokenAsync(user)}"))).StatusCode.ShouldBe(HttpStatusCode.OK);
        return (user, userId, chatId);
    }

    private async Task<T> InScopeAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    [Fact]
    public async Task Webhook_WithoutTheRightSecret_IsRefused_AndNothingIsStored()
    {
        var chatId = NewChat();
        var update = Message(chatId, "/start");

        (await PostUpdateAsync(update, secret: null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await PostUpdateAsync(update, secret: "wrong-secret-wrong-secret-wrong-secret")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        Telegram.SentTo(chatId).ShouldBeEmpty();
    }

    [Fact]
    public async Task LinkFromTheApp_ConnectsTheChat_OnceOnly_AndTurnsOnTheUsualReminders()
    {
        var userId = Guid.NewGuid();
        var user = _factory.CreateAuthenticatedClient(userId);
        var chatId = NewChat();

        var before = await user.GetFromJsonAsync<JsonElement>("/api/telegram", Ct);
        before.GetProperty("available").GetBoolean().ShouldBeTrue();
        before.GetProperty("connected").GetBoolean().ShouldBeFalse();

        var token = await LinkTokenAsync(user);
        await PostUpdateAsync(Message(chatId, $"/start {token}"));

        var after = await user.GetFromJsonAsync<JsonElement>("/api/telegram", Ct);
        after.GetProperty("connected").GetBoolean().ShouldBeTrue();
        Telegram.SentTo(chatId).Last().Text.ShouldContain("Telegram");

        var settings = await user.GetFromJsonAsync<JsonElement>("/api/notifications/settings", Ct);
        settings.GetProperty("telegramDailyReminder").GetBoolean().ShouldBeTrue();
        settings.GetProperty("telegramStreakReminder").GetBoolean().ShouldBeTrue();
        settings.GetProperty("telegramWeeklyDigest").GetBoolean().ShouldBeFalse();

        // The same link from another chat binds nothing
        var other = NewChat();
        await PostUpdateAsync(Message(other, $"/start {token}"));
        (await InScopeAsync(db => db.TelegramLinks.SingleAsync(x => x.UserId == userId, Ct))).ChatId.ShouldBe(chatId);
        (await InScopeAsync(db => db.TelegramLinks.AnyAsync(x => x.ChatId == other, Ct))).ShouldBeFalse();

        // Only the hash of a token is kept
        (await InScopeAsync(db => db.TelegramLinkTokens.AnyAsync(x => x.TokenHash == token, Ct))).ShouldBeFalse();
    }

    [Fact]
    public async Task ExpiredLink_BindsNothing()
    {
        var userId = Guid.NewGuid();
        var token = await LinkTokenAsync(_factory.CreateAuthenticatedClient(userId));
        await InScopeAsync(db => db.TelegramLinkTokens.Where(x => x.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)), Ct));
        var chatId = NewChat();

        await PostUpdateAsync(Message(chatId, $"/start {token}"));

        (await InScopeAsync(db => db.TelegramLinks.AnyAsync(x => x.UserId == userId, Ct))).ShouldBeFalse();
        Telegram.SentTo(chatId).Single().Buttons.Single().Url!.ShouldEndWith(TelegramTexts.SettingsPath);
    }

    [Fact]
    public async Task TheSameUpdateTwice_IsHandledOnce()
    {
        var chatId = NewChat();
        var update = Message(chatId, "/start", updateId: Interlocked.Increment(ref _nextUpdate));

        (await PostUpdateAsync(update)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await PostUpdateAsync(update)).StatusCode.ShouldBe(HttpStatusCode.OK);

        Telegram.SentTo(chatId).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GroupChats_AreIgnored()
    {
        var groupId = -NewChat();
        var update = JsonSerializer.Serialize(new
        {
            update_id = Interlocked.Increment(ref _nextUpdate),
            message = new { message_id = 1, chat = new { id = groupId, type = "group" }, text = "/today" },
        });

        (await PostUpdateAsync(update)).StatusCode.ShouldBe(HttpStatusCode.OK);

        Telegram.SentTo(groupId).ShouldBeEmpty();
    }

    [Fact]
    public async Task Commands_AnswerForTheLinkedUserOnly()
    {
        var (_, _, chatId) = await ConnectedAsync();
        var stranger = NewChat();

        await PostUpdateAsync(Message(chatId, "/today"));
        await PostUpdateAsync(Message(chatId, "/streak"));
        await PostUpdateAsync(Message(stranger, "/today"));

        var replies = Telegram.SentTo(chatId);
        replies[^2].Buttons.Single().Url!.ShouldEndWith(TelegramTexts.TodayPath);
        replies[^1].Text.ShouldNotBeNullOrWhiteSpace();
        // A chat without a link learns nothing about anyone
        Telegram.SentTo(stranger).Single().Buttons.Single().Url!.ShouldEndWith(TelegramTexts.SettingsPath);
    }

    [Fact]
    public async Task ChatOfAnotherAccount_MovesOnlyAfterTheButtonInThatChat()
    {
        var (first, firstId, chatId) = await ConnectedAsync();
        var secondId = Guid.NewGuid();
        var second = _factory.CreateAuthenticatedClient(secondId);

        await PostUpdateAsync(Message(chatId, $"/start {await LinkTokenAsync(second)}"));

        // Asked, not moved yet
        var question = Telegram.SentTo(chatId).Last();
        var move = question.Buttons.Single().CallbackData!;
        (await InScopeAsync(db => db.TelegramLinks.SingleAsync(x => x.ChatId == chatId, Ct))).UserId.ShouldBe(firstId);

        // The button pressed in some other chat does nothing
        var elsewhere = NewChat();
        await PostUpdateAsync(Callback(elsewhere, move));
        (await InScopeAsync(db => db.TelegramLinks.SingleAsync(x => x.ChatId == chatId, Ct))).UserId.ShouldBe(firstId);

        await PostUpdateAsync(Callback(chatId, move));

        (await InScopeAsync(db => db.TelegramLinks.SingleAsync(x => x.ChatId == chatId, Ct))).UserId.ShouldBe(secondId);
        (await first.GetFromJsonAsync<JsonElement>("/api/telegram", Ct)).GetProperty("connected").GetBoolean().ShouldBeFalse();
        (await second.GetFromJsonAsync<JsonElement>("/api/telegram", Ct)).GetProperty("connected").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Stop_InTheBot_OrUnlink_InTheApp_Disconnects()
    {
        var (_, byBotId, botChat) = await ConnectedAsync();
        await PostUpdateAsync(Message(botChat, "/stop"));
        (await InScopeAsync(db => db.TelegramLinks.AnyAsync(x => x.UserId == byBotId, Ct))).ShouldBeFalse();

        var (app, byAppId, _) = await ConnectedAsync();
        (await app.DeleteAsync("/api/telegram", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await InScopeAsync(db => db.TelegramLinks.AnyAsync(x => x.UserId == byAppId, Ct))).ShouldBeFalse();
    }

    private async Task<Guid> QueueReminderAsync(Guid userId, DateTime? createdAt = null)
    {
        var id = Guid.NewGuid();
        var now = createdAt ?? DateTime.UtcNow;
        await InScopeAsync(async db =>
        {
            db.UserNotifications.Add(new UserNotification
            {
                Id = id,
                UserId = userId,
                Type = NotificationType.DailyReview,
                PeriodKey = $"t-{id:N}"[..16],
                Data = JsonSerializer.SerializeToDocument(new DailyReviewData(6, 0, []), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                CreatedAt = now,
                TelegramQueuedAt = now,
            });
            return await db.SaveChangesAsync(Ct);
        });
        return id;
    }

    private async Task DeliverAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITelegramDeliveryService>().DeliverAsync(Ct);
    }

    [Fact]
    public async Task QueuedReminder_IsSentOnce_EvenWhenTheSenderRunsAgain()
    {
        var (_, userId, chatId) = await ConnectedAsync();
        var sentBefore = Telegram.SentTo(chatId).Count;
        var id = await QueueReminderAsync(userId);

        await DeliverAsync();
        await DeliverAsync();

        Telegram.SentTo(chatId).Count.ShouldBe(sentBefore + 1);
        // No profile yet, so the interface language is the default one
        Telegram.SentTo(chatId).Last().Text.ShouldContain("6 words");
        (await InScopeAsync(db => db.UserNotifications.SingleAsync(x => x.Id == id, Ct))).TelegramSentAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task BlockedBot_IsShownInTheApp_UntilTheUserWritesToItAgain()
    {
        var (user, userId, chatId) = await ConnectedAsync();
        Telegram.AnswerFor(chatId, new TelegramSendResult(TelegramSendStatus.Blocked));
        var id = await QueueReminderAsync(userId);

        await DeliverAsync();

        (await user.GetFromJsonAsync<JsonElement>("/api/telegram", Ct)).GetProperty("blocked").GetBoolean().ShouldBeTrue();
        (await InScopeAsync(db => db.UserNotifications.SingleAsync(x => x.Id == id, Ct))).TelegramFailedAt.ShouldNotBeNull();

        Telegram.AnswerFor(chatId, TelegramSendResult.Sent);
        await PostUpdateAsync(Message(chatId, "/streak"));

        (await user.GetFromJsonAsync<JsonElement>("/api/telegram", Ct)).GetProperty("blocked").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task TelegramChoices_AreSavedWithTheOtherReminderSettings()
    {
        var user = _factory.CreateAuthenticatedClient(Guid.NewGuid());

        var response = await user.PutAsJsonAsync("/api/notifications/settings", new { telegramWeeklyDigest = true }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("telegramWeeklyDigest").GetBoolean().ShouldBeTrue();
    }
}

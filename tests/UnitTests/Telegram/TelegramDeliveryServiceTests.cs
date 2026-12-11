using System.Text.Json;
using Application.DTOs.Notification;
using Application.Email;
using Application.Interfaces;
using Application.Services;
using Application.Telegram;
using Domain.Utility.Notification;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;

namespace UnitTests.Telegram;

public class TelegramDeliveryServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 9, 0, 0, DateTimeKind.Utc);

    private readonly Mock<ITelegramRepository> _repo = new();
    private readonly Mock<ITelegramClient> _client = new();
    private readonly Mock<TimeProvider> _time = new();
    private readonly List<TimeSpan> _waits = [];
    private readonly List<TelegramDelivery> _due = [];

    public TelegramDeliveryServiceTests()
    {
        _time.Setup(x => x.GetUtcNow()).Returns(new DateTimeOffset(Now));
        _client.Setup(x => x.IsConfigured).Returns(true);
        _client.Setup(x => x.SendMessageAsync(It.IsAny<long>(), It.IsAny<TelegramMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(TelegramSendResult.Sent);
        _repo.Setup(x => x.GetDueDeliveriesAsync(It.IsAny<DateTime>(), It.IsAny<int>())).ReturnsAsync(_due);
        _repo.Setup(x => x.TryClaimAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<DateTime>())).ReturnsAsync(true);
    }

    private TelegramDeliveryService Create(TelegramOptions? options = null) => new(
        _repo.Object, _client.Object, options ?? new TelegramOptions(), new EmailOptions(), _time.Object,
        NullLogger<TelegramDeliveryService>.Instance,
        (delay, _) =>
        {
            _waits.Add(delay);
            return Task.CompletedTask;
        });

    private TelegramDelivery Queue(long? chatId = 100, bool blocked = false, int attempts = 0, double hoursAgo = 0.1)
    {
        var data = JsonSerializer.SerializeToDocument(new DailyReviewData(4, 0, []), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var delivery = new TelegramDelivery(Guid.NewGuid(), Guid.NewGuid(), NotificationType.DailyReview, data,
            Now.AddHours(-hoursAgo), attempts, chatId, blocked, "uk");
        _due.Add(delivery);
        return delivery;
    }

    private void Answer(TelegramSendResult result) =>
        _client.Setup(x => x.SendMessageAsync(It.IsAny<long>(), It.IsAny<TelegramMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    [Fact]
    public async Task Sent_IsMarked_AfterItWasClaimed()
    {
        var delivery = Queue();

        (await Create().DeliverAsync()).ShouldBe(1);

        _repo.Verify(x => x.TryClaimAsync(delivery.NotificationId, Now, Now.AddMinutes(5)), Times.Once);
        _repo.Verify(x => x.MarkSentAsync(delivery.NotificationId, Now), Times.Once);
        _client.Verify(x => x.SendMessageAsync(100, It.Is<TelegramMessage>(m => m.Text.Contains("4 слова")), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task TheSameReminder_OnTwoDaysRunning_IsWordedDifferently()
    {
        var user = Guid.NewGuid();
        var data = JsonSerializer.SerializeToDocument(new DailyReviewData(4, 0, []), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        _due.Add(new TelegramDelivery(Guid.NewGuid(), user, NotificationType.DailyReview, data, Now.AddHours(-0.2), 0, 100, false, "uk", "2026-12-01"));
        _due.Add(new TelegramDelivery(Guid.NewGuid(), user, NotificationType.DailyReview, data, Now.AddHours(-0.1), 0, 100, false, "uk", "2026-12-02"));
        var sent = new List<TelegramMessage>();
        _client.Setup(x => x.SendMessageAsync(100, It.IsAny<TelegramMessage>(), It.IsAny<CancellationToken>()))
            .Callback<long, TelegramMessage, CancellationToken>((_, message, _) => sent.Add(message))
            .ReturnsAsync(TelegramSendResult.Sent);

        await Create().DeliverAsync();

        sent.Count.ShouldBe(2);
        sent[0].Text.ShouldNotBe(sent[1].Text);
        sent.ShouldAllBe(x => x.Text.Contains("4 слова"));
    }

    [Fact]
    public async Task ClaimedByAnotherSender_IsLeftAlone()
    {
        Queue();
        _repo.Setup(x => x.TryClaimAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<DateTime>())).ReturnsAsync(false);

        (await Create().DeliverAsync()).ShouldBe(0);

        _client.Verify(x => x.SendMessageAsync(It.IsAny<long>(), It.IsAny<TelegramMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BlockedBot_MarksTheChat_AndGivesUp()
    {
        var delivery = Queue();
        Answer(new TelegramSendResult(TelegramSendStatus.Blocked));

        await Create().DeliverAsync();

        _repo.Verify(x => x.MarkBlockedAsync(delivery.UserId, Now), Times.Once);
        _repo.Verify(x => x.MarkFailedAsync(delivery.NotificationId, Now), Times.Once);
    }

    [Fact]
    public async Task TooManyRequests_WaitsAsAsked_WithoutCountingAnAttempt()
    {
        var delivery = Queue(attempts: 1);
        Answer(new TelegramSendResult(TelegramSendStatus.RateLimited, TimeSpan.FromSeconds(7)));

        await Create().DeliverAsync();

        _repo.Verify(x => x.RetryLaterAsync(delivery.NotificationId, 1, Now.AddSeconds(7)), Times.Once);
        _waits.ShouldContain(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public async Task ALongPause_EndsTheRun()
    {
        Queue(chatId: 1);
        Queue(chatId: 2);
        Answer(new TelegramSendResult(TelegramSendStatus.RateLimited, TimeSpan.FromMinutes(2)));

        await Create().DeliverAsync();

        _client.Verify(x => x.SendMessageAsync(It.IsAny<long>(), It.IsAny<TelegramMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ServerError_IsTriedAgainLater_ThenGivenUp()
    {
        var first = Queue(chatId: 1, attempts: 0);
        var last = Queue(chatId: 2, attempts: 4);
        Answer(new TelegramSendResult(TelegramSendStatus.Failed));

        await Create().DeliverAsync();

        _repo.Verify(x => x.RetryLaterAsync(first.NotificationId, 1, Now.AddMinutes(2)), Times.Once);
        _repo.Verify(x => x.MarkFailedAsync(last.NotificationId, Now), Times.Once);
    }

    [Fact]
    public async Task Unlinked_Blocked_OrTooLate_IsNeverSent()
    {
        var unlinked = Queue(chatId: null);
        var blocked = Queue(blocked: true);
        var late = Queue(hoursAgo: 13);

        await Create().DeliverAsync();

        _client.Verify(x => x.SendMessageAsync(It.IsAny<long>(), It.IsAny<TelegramMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        foreach (var delivery in new[] { unlinked, blocked, late })
            _repo.Verify(x => x.MarkFailedAsync(delivery.NotificationId, Now), Times.Once);
    }

    [Fact]
    public async Task OneChat_GetsAtMostOneMessageASecond()
    {
        Queue(chatId: 5);
        Queue(chatId: 5);

        await Create(new TelegramOptions { MessagesPerSecond = 25 }).DeliverAsync();

        // The clock stands still here, so the second message waits the whole second
        _waits.ShouldContain(TimeSpan.FromSeconds(1));
        _waits.Count(x => x == TimeSpan.FromSeconds(1.0 / 25)).ShouldBe(2);
    }

    [Fact]
    public async Task WithoutABot_NothingIsRead()
    {
        Queue();
        _client.Setup(x => x.IsConfigured).Returns(false);

        (await Create().DeliverAsync()).ShouldBe(0);

        _repo.Verify(x => x.GetDueDeliveriesAsync(It.IsAny<DateTime>(), It.IsAny<int>()), Times.Never);
    }
}

using Application.DTOs.Notification;
using Application.DTOs.Statistics;
using Application.Email;
using Application.Interfaces;
using Application.Notifications;
using Domain.Entities;
using Domain.Utility.Notification;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;

namespace UnitTests.Notifications;

public class NotificationGeneratorTests
{
    private readonly Mock<INotificationRepository> _repo = new();
    private readonly Mock<IStudyActivityService> _activity = new();
    private readonly Mock<IEmailSender> _email = new();
    private readonly Mock<TimeProvider> _time = new();
    private readonly List<UserNotification> _added = [];

    private NotificationRecipient _settings = new(
        Guid.NewGuid(),
        "Europe/Kyiv",
        "uk",
        "user@example.com",
        EmailDailyReminder: true,
        EmailWeeklyDigest: false,
        EmailStreakReminder: false);

    public NotificationGeneratorTests()
    {
        _repo.Setup(x => x.TryAddAsync(It.IsAny<UserNotification>()))
            .Callback<UserNotification>(_added.Add)
            .ReturnsAsync(true);
        _email.Setup(x => x.IsConfigured).Returns(true);
        _activity.Setup(x => x.GetTodayAsync(It.IsAny<Guid>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new TodayDto
            {
                LocalDate = "2026-10-21", DueWords = 23, NewWords = 2, Dictionaries = [],
                StreakDays = 3, StudiedToday = false, StreakAtRisk = false,
            });
        _activity.Setup(x => x.GetStreakAsync(It.IsAny<Guid>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new StudyStreakDto { CurrentStreakDays = 3, StudiedToday = false });
    }

    private NotificationGenerator Create() => new(
        _repo.Object, new Mock<IUserProfileRepository>().Object, _activity.Object, _email.Object, new NotificationOptions(), new EmailOptions(),
        _time.Object, NullLogger<NotificationGenerator>.Instance);

    // Wednesday; Kyiv is UTC+3 until the last Sunday of October
    private static DateTime KyivTime(int hour) => new(2026, 10, 21, hour - 3, 10, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Morning_MakesDailyReminderAndSendsEmail()
    {
        var created = await Create().GenerateForUserAsync(_settings, KyivTime(9));

        created.ShouldBe(1);
        _added.Single().Type.ShouldBe(NotificationType.DailyReview);
        _added.Single().PeriodKey.ShouldBe("2026-10-21");
        _email.Verify(x => x.SendAsync(
            It.Is<OutgoingEmail>(e => e.To == "user@example.com" && e.Subject.Contains("23 слова")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReminderEmail_ManageLink_LeadsToTheSettings()
    {
        OutgoingEmail? sent = null;
        _email.Setup(x => x.SendAsync(It.IsAny<OutgoingEmail>(), It.IsAny<CancellationToken>()))
            .Callback<OutgoingEmail, CancellationToken>((email, _) => sent = email)
            .Returns(Task.CompletedTask);

        await Create().GenerateForUserAsync(_settings, KyivTime(9));

        // The button opens Today; "manage reminders" opens the switches on the account page
        sent.ShouldNotBeNull();
        sent.Html.ShouldContain($"{NotificationTexts.SettingsPath}\"");
        sent.Text.ShouldContain(NotificationTexts.SettingsPath);
    }

    [Fact]
    public async Task AlreadyMadeToday_DoesNothing()
    {
        _repo.Setup(x => x.ExistsAsync(_settings.UserId, NotificationType.DailyReview, "2026-10-21")).ReturnsAsync(true);

        (await Create().GenerateForUserAsync(_settings, KyivTime(10))).ShouldBe(0);

        _email.Verify(x => x.SendAsync(It.IsAny<OutgoingEmail>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OtherJobMadeItFirst_NoEmail()
    {
        _repo.Setup(x => x.TryAddAsync(It.IsAny<UserNotification>())).ReturnsAsync(false);

        (await Create().GenerateForUserAsync(_settings, KyivTime(9))).ShouldBe(0);

        _email.Verify(x => x.SendAsync(It.IsAny<OutgoingEmail>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task EmailsOff_OnlyInAppReminder()
    {
        _settings = _settings with { EmailDailyReminder = false };

        (await Create().GenerateForUserAsync(_settings, KyivTime(9))).ShouldBe(1);

        _email.Verify(x => x.SendAsync(It.IsAny<OutgoingEmail>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Evening_StreakNotStudied_MakesStreakReminder()
    {
        var created = await Create().GenerateForUserAsync(_settings, KyivTime(20));

        created.ShouldBe(1);
        _added.Single().Type.ShouldBe(NotificationType.StreakAtRisk);
        // Streak emails are off for this user
        _email.Verify(x => x.SendAsync(It.IsAny<OutgoingEmail>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Evening_AlreadyStudied_NoStreakReminder()
    {
        _activity.Setup(x => x.GetStreakAsync(It.IsAny<Guid>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new StudyStreakDto { CurrentStreakDays = 4, StudiedToday = true });

        (await Create().GenerateForUserAsync(_settings, KyivTime(21))).ShouldBe(0);
    }

    [Fact]
    public async Task Afternoon_Nothing()
    {
        (await Create().GenerateForUserAsync(_settings, KyivTime(14))).ShouldBe(0);
    }

    [Fact]
    public async Task MondayMorning_MakesWeeklyDigestForLastWeek()
    {
        _activity.Setup(x => x.GetWeekAsync(It.IsAny<Guid>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateOnly>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new WeeklyDigestData("2026-10-19", "2026-10-25", 4, 3, 2, 10, 80, null, 75, 30, []));
        _settings = _settings with { EmailDailyReminder = false };

        // Monday 26 October, 09:10 in Kyiv (UTC+2 after the clock change)
        await Create().GenerateForUserAsync(_settings, new DateTime(2026, 10, 26, 7, 10, 0, DateTimeKind.Utc));

        _added.ShouldContain(x => x.Type == NotificationType.WeeklyDigest && x.PeriodKey == "2026-W43");
    }

    [Fact]
    public async Task Morning_AlreadyStudiedToday_NoDailyReminder()
    {
        _activity.Setup(x => x.GetTodayAsync(It.IsAny<Guid>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new TodayDto
            {
                LocalDate = "2026-10-21", DueWords = 23, NewWords = 2, Dictionaries = [],
                StreakDays = 4, StudiedToday = true, StreakAtRisk = false,
            });

        (await Create().GenerateForUserAsync(_settings, KyivTime(9))).ShouldBe(0);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    // No chat, or a blocked bot: nothing waits for Telegram
    [InlineData(false, true, false)]
    public async Task Telegram_IsQueuedOnlyWithAChatAndTheKindOn(bool hasTelegram, bool dailyOn, bool queued)
    {
        _settings = _settings with { HasTelegram = hasTelegram, TelegramDailyReminder = dailyOn };

        await Create().GenerateForUserAsync(_settings, KyivTime(9));

        (_added.Single().TelegramQueuedAt is not null).ShouldBe(queued);
    }

    [Fact]
    public async Task Telegram_SenderIsCalledAfterTheRun_WhenSomethingWaits()
    {
        var jobs = new Mock<ITelegramJobs>();
        var profiles = new Mock<IUserProfileRepository>();
        profiles.SetupSequence(x => x.GetRecipientsPageAsync(It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync([_settings with { HasTelegram = true, TelegramDailyReminder = true }])
            .ReturnsAsync([]);
        _time.Setup(x => x.GetUtcNow()).Returns(new DateTimeOffset(KyivTime(9)));
        var generator = new NotificationGenerator(_repo.Object, profiles.Object, _activity.Object, _email.Object,
            new NotificationOptions(), new EmailOptions(), _time.Object, NullLogger<NotificationGenerator>.Instance, jobs.Object);

        await generator.RunAsync();

        jobs.Verify(x => x.DeliverSoon(), Times.Once);
    }

    [Theory]
    // Oldest first, the last one is today
    [InlineData(new[] { true, true, false }, 3, 0)]
    [InlineData(new[] { true, false, false }, 0, 1)]
    [InlineData(new[] { true, false, false, false, false }, 0, 3)]
    // Never studied: not "away", a newcomer
    [InlineData(new[] { false, false, false }, 0, 0)]
    public void DaysAway_CountsMissedDaysBeforeToday(bool[] recent, int current, int expected)
    {
        var streak = new StudyStreakDto { CurrentStreakDays = current, LongestStreakDays = recent.Any(x => x) ? 2 : 0, RecentDays = [..recent] };

        NotificationGenerator.DaysAway(streak).ShouldBe(expected);
    }

    [Fact]
    public void DailyReview_GetsFirmerTheLongerTheUserIsAway_NeverTheSame()
    {
        string Line(int days) => NotificationTexts.DailyReview("uk", new DailyReviewData(5, 0, [], 0, days)).Lines[1];

        var lines = new[] { Line(0), Line(1), Line(4), Line(10) };

        lines.Distinct().Count().ShouldBe(4);
        Line(2).ShouldBe(Line(1));
        Line(6).ShouldBe(Line(4));
        NotificationTexts.DailyReview("en-GB", new DailyReviewData(5, 0, [], 0, 10)).Lines[1].ShouldContain("while");
    }

    private NotificationGenerator WithGroups(IGroupNotifications groups) => new(
        _repo.Object, new Mock<IUserProfileRepository>().Object, _activity.Object, _email.Object, new NotificationOptions(), new EmailOptions(),
        _time.Object, NullLogger<NotificationGenerator>.Instance, null, groups);

    [Fact]
    public async Task Evening_AGroupWaiting_RemindsEvenWithoutAStreakOfOnesOwn()
    {
        _activity.Setup(x => x.GetStreakAsync(It.IsAny<Guid>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new StudyStreakDto { CurrentStreakDays = 0, StudiedToday = false });
        var groups = new Mock<IGroupNotifications>();
        groups.Setup(x => x.WaitingAsync(_settings.UserId)).ReturnsAsync([new GroupWaitingData(Guid.NewGuid(), "Артиклі", 2, 3, 4)]);

        (await WithGroups(groups.Object).GenerateForUserAsync(_settings, KyivTime(20))).ShouldBe(1);

        var data = System.Text.Json.JsonSerializer.Deserialize<StreakAtRiskData>(_added.Single().Data, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        data.StreakDays.ShouldBe(0);
        data.Groups!.Single().Name.ShouldBe("Артиклі");
    }

    [Fact]
    public async Task Morning_GroupDigest_OneForAllGroups_SentToTelegramOnlyWhenChosen()
    {
        var groups = new Mock<IGroupNotifications>();
        groups.Setup(x => x.DigestAsync(_settings.UserId))
            .ReturnsAsync(new GroupDigestData([new GroupDigestItem(Guid.NewGuid(), "A", ["Taras"], null, null, null, null)]));
        _settings = _settings with { EmailDailyReminder = false, HasTelegram = true, TelegramGroups = true };

        await WithGroups(groups.Object).GenerateForUserAsync(_settings, KyivTime(9));

        var digest = _added.Single(x => x.Type == NotificationType.GroupDigest);
        digest.PeriodKey.ShouldBe("2026-10-21");
        digest.TelegramQueuedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Morning_NothingInTheGroups_NoDigest()
    {
        var groups = new Mock<IGroupNotifications>();
        groups.Setup(x => x.DigestAsync(_settings.UserId)).ReturnsAsync((GroupDigestData?)null);

        await WithGroups(groups.Object).GenerateForUserAsync(_settings, KyivTime(9));

        _added.ShouldNotContain(x => x.Type == NotificationType.GroupDigest);
    }

    [Fact]
    public async Task MondayMorning_WeeklyRanking_ForTheWeekThatEnded()
    {
        _activity.Setup(x => x.GetWeekAsync(It.IsAny<Guid>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateOnly>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new WeeklyDigestData("2026-10-19", "2026-10-25", 0, 0, 0, 0, 0, null, 0, 0, []));
        var groups = new Mock<IGroupNotifications>();
        groups.Setup(x => x.WeeklyAsync(_settings.UserId))
            .ReturnsAsync(new WeeklyRankingData("2026-10-19", "2026-10-25", [new WeeklyRankingItem(Guid.NewGuid(), "A", 1, 3, 40, null)]));

        await WithGroups(groups.Object).GenerateForUserAsync(_settings, new DateTime(2026, 10, 26, 7, 10, 0, DateTimeKind.Utc));

        _added.ShouldContain(x => x.Type == NotificationType.WeeklyRanking && x.PeriodKey == "2026-W43");
    }
}

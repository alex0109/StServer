using System.Globalization;
using System.Text.Json;
using Application.DTOs.Notification;
using Application.Email;
using Application.Interfaces;
using Application.DTOs.Statistics;
using Application.Statistics;
using Domain.Entities;
using Domain.Utility.Notification;
using Microsoft.Extensions.Logging;

namespace Application.Notifications;

// Makes reminders and digests for users whose local time has come. Every reminder is unique
// per user, kind and day (or week), so a repeated run never makes or sends a second one
public class NotificationGenerator : INotificationGenerator
{
    private const int PageSize = 200;

    private static readonly JsonSerializerOptions DataJson = new(JsonSerializerDefaults.Web);

    private readonly INotificationRepository _repo;
    private readonly IUserProfileRepository _profiles;
    private readonly IStudyActivityService _activity;
    private readonly IEmailSender _emailSender;
    private readonly NotificationOptions _options;
    private readonly EmailOptions _emailOptions;
    private readonly TimeProvider _time;
    private readonly ILogger<NotificationGenerator> _logger;
    private readonly ITelegramJobs? _telegramJobs;
    private readonly IGroupNotifications? _groups;
    private int _telegramQueued;

    public NotificationGenerator(
        INotificationRepository repo,
        IUserProfileRepository profiles,
        IStudyActivityService activity,
        IEmailSender emailSender,
        NotificationOptions options,
        EmailOptions emailOptions,
        TimeProvider time,
        ILogger<NotificationGenerator> logger,
        ITelegramJobs? telegramJobs = null,
        IGroupNotifications? groups = null)
    {
        _telegramJobs = telegramJobs;
        _groups = groups;
        _repo = repo;
        _profiles = profiles;
        _activity = activity;
        _emailSender = emailSender;
        _options = options;
        _emailOptions = emailOptions;
        _time = time;
        _logger = logger;
    }

    public async Task RunAsync()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var skip = 0;
        var created = 0;

        while (true)
        {
            var page = await _profiles.GetRecipientsPageAsync(skip, PageSize);
            if (page.Count == 0) break;

            foreach (var settings in page)
            {
                try
                {
                    created += await GenerateForUserAsync(settings, now);
                }
                catch (Exception exception)
                {
                    // One user's problem must not stop reminders for everyone else
                    _logger.LogError(exception, "Reminders failed for user {UserId}", settings.UserId);
                }
            }

            skip += page.Count;
        }

        _logger.LogInformation("Reminder job made {Count} reminders", created);

        // Sent now rather than on the sender's next minute
        if (_telegramQueued > 0) _telegramJobs?.DeliverSoon();
    }

    internal async Task<int> GenerateForUserAsync(NotificationRecipient settings, DateTime now)
    {
        var timeZone = UserTimeZone.Resolve(settings.TimeZone);
        var local = UserTimeZone.ToLocal(now, timeZone);
        var today = DateOnly.FromDateTime(local);
        var created = 0;

        // The period keys stay per day and week, so a changed hour never sends a second reminder
        if (InWindow(local, settings.DailyReminderHour ?? _options.DailyReminderHour))
        {
            var key = today.ToString("yyyy-MM-dd");
            if (!await _repo.ExistsAsync(settings.UserId, NotificationType.DailyReview, key))
            {
                var todayData = await _activity.GetTodayAsync(settings.UserId, timeZone, now);
                // Who already studied today needs no reminder to study
                if ((todayData.DueWords > 0 || todayData.DueQuestions > 0) && !todayData.StudiedToday)
                {
                    var streak = await _activity.GetStreakAsync(settings.UserId, timeZone, now);
                    var data = new DailyReviewData(todayData.DueWords, todayData.NewWords, todayData.Dictionaries,
                        todayData.DueQuestions, DaysAway(streak));
                    created += await CreateAsync(settings, NotificationType.DailyReview, key, data, now,
                        settings.EmailDailyReminder ? NotificationTexts.DailyReview(settings.Language, data) : null,
                        settings.TelegramDailyReminder);
                }
            }
        }

        // Groups: one morning message for all of them, after the day each group closed
        if (_groups is not null && InWindow(local, settings.DailyReminderHour ?? _options.DailyReminderHour))
        {
            var key = today.ToString("yyyy-MM-dd");
            if (!await _repo.ExistsAsync(settings.UserId, NotificationType.GroupDigest, key)
                && await _groups.DigestAsync(settings.UserId) is { } digest)
            {
                created += await CreateAsync(settings, NotificationType.GroupDigest, key, digest, now, null, settings.TelegramGroups);
            }
        }

        if (InWindow(local, settings.StreakReminderHour ?? _options.StreakReminderHour))
        {
            var key = today.ToString("yyyy-MM-dd");
            if (!await _repo.ExistsAsync(settings.UserId, NotificationType.StreakAtRisk, key))
            {
                var streak = await _activity.GetStreakAsync(settings.UserId, timeZone, now);
                var own = streak.CurrentStreakDays > 0 && !streak.StudiedToday;
                // A shared streak waits for the user even when theirs doesn't
                var waiting = _groups is null ? [] : await _groups.WaitingAsync(settings.UserId);
                if (own || waiting.Count > 0)
                {
                    var data = new StreakAtRiskData(own ? streak.CurrentStreakDays : 0, waiting.Count > 0 ? waiting : null);
                    created += await CreateAsync(settings, NotificationType.StreakAtRisk, key, data, now,
                        settings.EmailStreakReminder ? NotificationTexts.StreakAtRisk(settings.Language, data) : null,
                        settings.TelegramStreakReminder);
                }
            }
        }

        if (local.DayOfWeek == _options.WeeklyDigestDay && InWindow(local, _options.WeeklyDigestHour))
        {
            // The digest is about the week that just ended
            var lastWeekDay = today.AddDays(-1).ToDateTime(TimeOnly.MinValue);
            var key = $"{ISOWeek.GetYear(lastWeekDay)}-W{ISOWeek.GetWeekOfYear(lastWeekDay):00}";

            if (!await _repo.ExistsAsync(settings.UserId, NotificationType.WeeklyDigest, key))
            {
                var data = await _activity.GetWeekAsync(settings.UserId, timeZone, today, now);
                if (data.HasActivity)
                {
                    created += await CreateAsync(settings, NotificationType.WeeklyDigest, key, data, now,
                        settings.EmailWeeklyDigest ? NotificationTexts.WeeklyDigest(settings.Language, data) : null,
                        settings.TelegramWeeklyDigest);
                }
            }

            if (_groups is not null && !await _repo.ExistsAsync(settings.UserId, NotificationType.WeeklyRanking, key)
                && await _groups.WeeklyAsync(settings.UserId) is { } ranking)
            {
                created += await CreateAsync(settings, NotificationType.WeeklyRanking, key, ranking, now, null, settings.TelegramGroups);
            }
        }

        return created;
    }

    // Days in a row without study before today, from the last two weeks; someone who never studied isn't "away"
    internal static int DaysAway(StudyStreakDto streak)
    {
        if (streak.CurrentStreakDays == 0 && streak.LongestStreakDays == 0) return 0;

        var days = streak.RecentDays;
        var away = 0;
        for (var i = days.Count - 2; i >= 0 && !days[i]; i--) away++;
        return away;
    }

    private bool InWindow(DateTime local, int hour) =>
        local.Hour >= hour && local.Hour < hour + _options.WindowHours;

    private async Task<int> CreateAsync<T>(
        NotificationRecipient settings,
        NotificationType type,
        string periodKey,
        T data,
        DateTime now,
        NotificationTexts.EmailText? email,
        bool telegram)
    {
        var notification = new UserNotification
        {
            Id = Guid.NewGuid(),
            UserId = settings.UserId,
            Type = type,
            PeriodKey = periodKey,
            Data = JsonSerializer.SerializeToDocument(data, DataJson),
            CreatedAt = now,
            // The Telegram sender picks it up; it is never sent twice, the row is the mark
            TelegramQueuedAt = telegram && settings.HasTelegram ? now : null,
        };

        // The row is the "already sent" mark: if another run made it first, nothing is sent
        if (!await _repo.TryAddAsync(notification)) return 0;
        if (notification.TelegramQueuedAt is not null) _telegramQueued++;

        if (email is not null && settings.Email is not null && _emailSender.IsConfigured)
        {
            try
            {
                await _emailSender.SendAsync(BuildEmail(settings, email));
                notification.EmailSentAt = _time.GetUtcNow().UtcDateTime;
                await _repo.SaveChangesAsync();
            }
            catch (Exception exception)
            {
                // Not retried: a late reminder is worse than a missing one, the in-app one stays
                _logger.LogWarning(exception, "Reminder email {Type} failed for user {UserId}", type, settings.UserId);
            }
        }

        return 1;
    }

    private OutgoingEmail BuildEmail(NotificationRecipient settings, NotificationTexts.EmailText text)
    {
        var url = $"{_emailOptions.AppUrl.TrimEnd('/')}{text.Path}";
        // "Manage reminders" leads to the switches, not to where the button goes
        var settingsUrl = $"{_emailOptions.AppUrl.TrimEnd('/')}{NotificationTexts.SettingsPath}";
        var body = string.Concat(text.Lines.Select(EmailTemplates.Paragraph)) + EmailTemplates.Button(text.Button, url);
        var footer =
            $"{EmailTemplates.Encode(NotificationTexts.Footer(settings.Language))} " +
            $"<a href=\"{EmailTemplates.Encode(settingsUrl)}\" style=\"color:#525252\">{EmailTemplates.Encode(NotificationTexts.ManageLink(settings.Language))}</a>";

        return new OutgoingEmail(
            settings.Email!,
            text.Subject,
            EmailTemplates.Layout(text.Title, body, footer),
            $"{string.Join("\n", text.Lines)}\n\n{text.Button}: {url}\n\n{NotificationTexts.Footer(settings.Language)}\n" +
            $"{NotificationTexts.ManageLink(settings.Language)}: {settingsUrl}");
    }
}

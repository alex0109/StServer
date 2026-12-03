namespace Application.DTOs.Notification;

public class NotificationSettingsDto
{
    // Null until the client sent the time zone for the first time
    public string? TimeZone { get; init; }
    public required string Language { get; init; }
    // Address the emails go to, null while emails are off
    public string? Email { get; init; }
    public bool EmailDailyReminder { get; init; }
    public bool EmailWeeklyDigest { get; init; }
    public bool EmailStreakReminder { get; init; }
    // Sent only while a Telegram chat is connected
    public bool TelegramDailyReminder { get; init; }
    public bool TelegramWeeklyDigest { get; init; }
    public bool TelegramStreakReminder { get; init; }
    public bool TelegramGroups { get; init; }
    // Phrases from other members of the user's groups
    public bool AllowNudges { get; init; } = true;
}

// Only the sent fields change
public class NotificationSettingsUpdateDto
{
    public string? TimeZone { get; set; }
    public string? Language { get; set; }
    public bool? EmailDailyReminder { get; set; }
    public bool? EmailWeeklyDigest { get; set; }
    public bool? EmailStreakReminder { get; set; }
    public bool? TelegramDailyReminder { get; set; }
    public bool? TelegramWeeklyDigest { get; set; }
    public bool? TelegramStreakReminder { get; set; }
    public bool? TelegramGroups { get; set; }
    public bool? AllowNudges { get; set; }
}

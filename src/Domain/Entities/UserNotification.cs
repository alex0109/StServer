using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Domain.Utility.Notification;

namespace Domain.Entities;

// A reminder or digest made by a background job. The texts are built on the client from
// Type and Data, so they follow the language the user reads in
public class UserNotification
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public NotificationType Type { get; set; }
    // Day ("2026-10-25") or week ("2026-W43") it belongs to; with the type it is unique per user,
    // which is the "already sent" mark
    [MaxLength(16)]
    public required string PeriodKey { get; set; }
    public required JsonDocument Data { get; set; }
    public required DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
    // Removed by the user: hidden from the feed, but kept so the same reminder for the same period
    // isn't made again; the cleanup job deletes it with the other old ones
    public DateTime? DismissedAt { get; set; }
    public DateTime? EmailSentAt { get; set; }

    // Telegram is sent by a job from these rows (an outbox): set when the user has the type on in Telegram
    public DateTime? TelegramQueuedAt { get; set; }
    public DateTime? TelegramSentAt { get; set; }
    // Given up: blocked bot, a refused message, too many failures or too late to still be useful
    public DateTime? TelegramFailedAt { get; set; }
    // Not sent before this moment: a sender holds the row for a while, a failure waits before the next try
    public DateTime? TelegramNextAttemptAt { get; set; }
    public int TelegramAttempts { get; set; }
}

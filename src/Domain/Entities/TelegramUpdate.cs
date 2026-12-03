namespace Domain.Entities;

// An update Telegram delivered, kept a few days so a repeated delivery is handled once. Nothing else is stored
public class TelegramUpdate
{
    public long UpdateId { get; set; }
    public required DateTime ReceivedAt { get; set; }
}

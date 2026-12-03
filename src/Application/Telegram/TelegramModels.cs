using System.Text.Json;

namespace Application.Telegram;

// A button under a message: a link, or a callback the bot handles
public sealed record TelegramButton(string Text, string? Url = null, string? CallbackData = null);

// Plain text only: names and numbers never need escaping, and nothing a user wrote can turn into markup
public sealed record TelegramMessage(string Text, IReadOnlyList<TelegramButton> Buttons)
{
    public TelegramMessage(string text, TelegramButton? button = null) : this(text, button is null ? [] : [button])
    {
    }
}

public enum TelegramSendStatus
{
    Sent,
    // 403: the user blocked the bot, or the chat is gone
    Blocked,
    // 429: wait RetryAfter before sending again
    RateLimited,
    // 400: the message itself is wrong; sending it again changes nothing
    Rejected,
    // Network or a server error: worth another try later
    Failed,
}

public sealed record TelegramSendResult(TelegramSendStatus Status, TimeSpan? RetryAfter = null)
{
    public static readonly TelegramSendResult Sent = new(TelegramSendStatus.Sent);
}

public enum TelegramIncomingKind
{
    Message,
    Callback,
    // The user blocked or unblocked the bot
    MemberStatus,
}

// What the bot uses from one update of a private chat
public sealed record TelegramIncoming(
    long UpdateId,
    TelegramIncomingKind Kind,
    long ChatId,
    string? Text,
    string? CallbackId,
    string? CallbackData,
    // Telegram's language of the user, e.g. "uk"; used while the chat isn't linked yet
    string? LanguageCode,
    // For MemberStatus: "kicked" when the bot was blocked, "member" when it is open again
    string? MemberStatus);

public static class TelegramUpdateParser
{
    public static long? UpdateId(JsonElement update) =>
        update.ValueKind == JsonValueKind.Object
        && update.TryGetProperty("update_id", out var id)
        && id.TryGetInt64(out var value)
            ? value
            : null;

    // Null for anything the bot doesn't handle: groups and channels, edits, stickers, and so on
    public static TelegramIncoming? Parse(JsonElement update)
    {
        if (UpdateId(update) is not long updateId) return null;

        if (update.TryGetProperty("message", out var message))
        {
            if (!IsPrivate(message, out var chatId)) return null;
            var text = String(message, "text");
            if (text is null) return null;

            return new TelegramIncoming(updateId, TelegramIncomingKind.Message, chatId, text.Trim(), null, null,
                Language(message), null);
        }

        if (update.TryGetProperty("callback_query", out var callback))
        {
            if (!callback.TryGetProperty("message", out var source) || !IsPrivate(source, out var chatId)) return null;
            var id = String(callback, "id");
            if (id is null) return null;

            return new TelegramIncoming(updateId, TelegramIncomingKind.Callback, chatId, null, id, String(callback, "data"),
                Language(callback), null);
        }

        if (update.TryGetProperty("my_chat_member", out var member))
        {
            if (!IsPrivate(member, out var chatId)) return null;
            var status = member.TryGetProperty("new_chat_member", out var next) ? String(next, "status") : null;
            if (status is null) return null;

            return new TelegramIncoming(updateId, TelegramIncomingKind.MemberStatus, chatId, null, null, null, null, status);
        }

        return null;
    }

    // "/start abc" is ("start", "abc"); "/today@studytracker_bot" is ("today", null)
    public static (string Command, string? Argument)? Command(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text[0] != '/') return null;

        var space = text.IndexOf(' ');
        var head = space < 0 ? text[1..] : text[1..space];
        var argument = space < 0 ? null : text[(space + 1)..].Trim();
        var at = head.IndexOf('@');
        if (at >= 0) head = head[..at];

        return head.Length == 0 ? null : (head.ToLowerInvariant(), string.IsNullOrEmpty(argument) ? null : argument);
    }

    private static bool IsPrivate(JsonElement holder, out long chatId)
    {
        chatId = 0;
        return holder.TryGetProperty("chat", out var chat)
               && String(chat, "type") == "private"
               && chat.TryGetProperty("id", out var id)
               && id.TryGetInt64(out chatId);
    }

    private static string? Language(JsonElement holder) =>
        holder.TryGetProperty("from", out var from) ? String(from, "language_code") : null;

    private static string? String(JsonElement holder, string name) =>
        holder.ValueKind == JsonValueKind.Object
        && holder.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

using System.Text.Json;
using Application.Email;
using Application.Interfaces;
using Application.Telegram;
using Domain.Entities;
using Microsoft.Extensions.Logging;

namespace Application.Services;

// The bot answers private chats only. A chat is bound to a user solely by a one-time token the user made
// in the app; nothing Telegram or anyone else sends about who the user is counts
public class TelegramBotService : ITelegramBotService
{
    private readonly ITelegramRepository _repo;
    private readonly ITelegramClient _client;
    private readonly INotificationRepository _notifications;
    private readonly IStudyActivityService _activity;
    private readonly IUserTimeZoneProvider _timeZones;
    private readonly EmailOptions _app;
    private readonly TimeProvider _time;
    private readonly ILogger<TelegramBotService> _logger;
    private readonly IGroupNotifications? _groups;

    public TelegramBotService(
        ITelegramRepository repo,
        ITelegramClient client,
        INotificationRepository notifications,
        IStudyActivityService activity,
        IUserTimeZoneProvider timeZones,
        EmailOptions app,
        TimeProvider time,
        ILogger<TelegramBotService> logger,
        IGroupNotifications? groups = null)
    {
        _groups = groups;
        _repo = repo;
        _client = client;
        _notifications = notifications;
        _activity = activity;
        _timeZones = timeZones;
        _app = app;
        _time = time;
        _logger = logger;
    }

    private string AppUrl => _app.AppUrl;

    public async Task HandleJsonAsync(string update)
    {
        using var document = JsonDocument.Parse(update);
        if (TelegramUpdateParser.Parse(document.RootElement) is { } incoming)
            await HandleAsync(incoming);
    }

    public async Task HandleAsync(TelegramIncoming incoming)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var link = await _repo.GetLinkByChatAsync(incoming.ChatId);

        if (incoming.Kind == TelegramIncomingKind.MemberStatus)
        {
            if (link is null) return;
            if (incoming.MemberStatus == "kicked") link.BlockedAt ??= now;
            else if (incoming.MemberStatus == "member") link.BlockedAt = null;
            await _repo.SaveChangesAsync();
            return;
        }

        // Writing to the bot means it is open again
        if (link?.BlockedAt is not null)
        {
            link.BlockedAt = null;
            await _repo.SaveChangesAsync();
        }

        var language = link is not null
            ? await _repo.GetLanguageAsync(link.UserId) ?? TelegramTexts.LanguageOf(incoming.LanguageCode)
            : TelegramTexts.LanguageOf(incoming.LanguageCode);

        if (incoming.Kind == TelegramIncomingKind.Callback && incoming.CallbackData == TelegramTexts.NudgesOffData)
        {
            if (incoming.CallbackId is { } id) await _client.AnswerCallbackAsync(id);
            if (link is null)
            {
                await ReplyAsync(incoming.ChatId, TelegramTexts.NotLinked(language, AppUrl));
                return;
            }

            var settings = await EnsureSettingsAsync(link.UserId, now);
            settings.AllowNudges = false;
            settings.UpdatedAt = now;
            await _repo.SaveChangesAsync();
            await ReplyAsync(incoming.ChatId, TelegramTexts.NudgesTurnedOff(language, AppUrl));
            return;
        }

        if (incoming.Kind == TelegramIncomingKind.Callback)
        {
            await HandleMoveAsync(incoming, now);
            return;
        }

        var command = TelegramUpdateParser.Command(incoming.Text);
        switch (command?.Command)
        {
            case "start" when command.Value.Argument is { } token:
                await LinkAsync(incoming.ChatId, token, link, language, now);
                break;
            case "start":
                await ReplyAsync(incoming.ChatId, link is null
                    ? TelegramTexts.Welcome(language, AppUrl)
                    : TelegramTexts.AlreadyLinked(language, AppUrl));
                break;
            case "today" when link is not null:
            {
                var timeZone = await _timeZones.GetAsync(link.UserId);
                var today = await _activity.GetTodayAsync(link.UserId, timeZone, now);
                await ReplyAsync(incoming.ChatId, TelegramTexts.Today(language, AppUrl, today));
                break;
            }
            case "streak" when link is not null:
            {
                var timeZone = await _timeZones.GetAsync(link.UserId);
                var streak = await _activity.GetStreakAsync(link.UserId, timeZone, now);
                var groups = _groups is null ? null : await _groups.StreaksAsync(link.UserId);
                await ReplyAsync(incoming.ChatId, TelegramTexts.Streak(language, AppUrl, streak, groups));
                break;
            }
            case "stop" when link is not null:
                _repo.RemoveLink(link);
                await _repo.SaveChangesAsync();
                await ReplyAsync(incoming.ChatId, TelegramTexts.Stopped(language, AppUrl));
                break;
            case "today" or "streak" or "stop":
                await ReplyAsync(incoming.ChatId, TelegramTexts.NotLinked(language, AppUrl));
                break;
            case "settings":
                await ReplyAsync(incoming.ChatId, TelegramTexts.Settings(language, AppUrl));
                break;
            default:
                await ReplyAsync(incoming.ChatId, link is null
                    ? TelegramTexts.Welcome(language, AppUrl)
                    : TelegramTexts.Help(language));
                break;
        }
    }

    private async Task LinkAsync(long chatId, string token, TelegramLink? chatLink, string language, DateTime now)
    {
        var row = await _repo.GetTokenByHashAsync(TelegramTokens.Hash(token));
        if (row is null || row.UsedAt is not null || row.ExpiresAt <= now)
        {
            await ReplyAsync(chatId, TelegramTexts.LinkExpired(language, AppUrl));
            return;
        }

        if (chatLink?.UserId == row.UserId)
        {
            row.UsedAt = now;
            await _repo.SaveChangesAsync();
            await ReplyAsync(chatId, TelegramTexts.AlreadyLinked(language, AppUrl));
            return;
        }

        // Another account has this chat: whoever holds the chat confirms the move with a button
        if (chatLink is not null)
        {
            row.PendingChatId = chatId;
            await _repo.SaveChangesAsync();
            await ReplyAsync(chatId, TelegramTexts.ChatTaken(language, row.Id));
            return;
        }

        await BindAsync(row, chatId, now);
        await ReplyAsync(chatId, TelegramTexts.Linked(await _repo.GetLanguageAsync(row.UserId) ?? language, AppUrl));
    }

    private async Task HandleMoveAsync(TelegramIncoming incoming, DateTime now)
    {
        var tokenId = TelegramTexts.MoveTokenId(incoming.CallbackData);
        var row = tokenId is Guid id ? await _repo.GetTokenAsync(id) : null;
        var language = TelegramTexts.LanguageOf(incoming.LanguageCode);

        if (incoming.CallbackId is { } callbackId) await _client.AnswerCallbackAsync(callbackId);

        // Only the chat the link was opened in, while the link is still good
        if (row is null || row.UsedAt is not null || row.ExpiresAt <= now || row.PendingChatId != incoming.ChatId)
        {
            await ReplyAsync(incoming.ChatId, TelegramTexts.LinkExpired(language, AppUrl));
            return;
        }

        await BindAsync(row, incoming.ChatId, now);
        await ReplyAsync(incoming.ChatId, TelegramTexts.Linked(await _repo.GetLanguageAsync(row.UserId) ?? language, AppUrl));
    }

    // The chat leaves any other account, and the user's earlier chat is replaced
    private async Task BindAsync(TelegramLinkToken row, long chatId, DateTime now)
    {
        var chatLink = await _repo.GetLinkByChatAsync(chatId);
        if (chatLink is not null && chatLink.UserId != row.UserId)
        {
            _repo.RemoveLink(chatLink);
            await _repo.SaveChangesAsync();
        }

        var link = await _repo.GetLinkByUserAsync(row.UserId);
        var isFirst = link is null;
        if (link is null)
        {
            await _repo.AddLinkAsync(new TelegramLink { UserId = row.UserId, ChatId = chatId, LinkedAt = now });
        }
        else
        {
            link.ChatId = chatId;
            link.LinkedAt = now;
            link.BlockedAt = null;
        }

        row.UsedAt = now;
        row.PendingChatId = null;

        // Connecting is the consent: the daily reminder and the streak warning start at once, unless the user
        // already chose Telegram reminders before
        if (isFirst) await TurnOnDefaultsAsync(row.UserId, now);

        await _repo.SaveChangesAsync();
        _logger.LogInformation("Telegram connected for user {UserId}", row.UserId);
    }

    private async Task<UserNotificationSettings> EnsureSettingsAsync(Guid userId, DateTime now)
    {
        var settings = await _notifications.GetSettingsAsync(userId);
        if (settings is not null) return settings;

        var timeZone = await _timeZones.GetAsync(userId);
        settings = new UserNotificationSettings
        {
            UserId = userId,
            // Legacy columns, kept in step with the profile
            TimeZone = timeZone.Id,
            Language = await _repo.GetLanguageAsync(userId) ?? "en-GB",
            CreatedAt = now,
        };
        await _notifications.AddSettingsAsync(settings);
        return settings;
    }

    private async Task TurnOnDefaultsAsync(Guid userId, DateTime now)
    {
        var settings = await EnsureSettingsAsync(userId, now);

        if (settings.TelegramDailyReminder || settings.TelegramStreakReminder || settings.TelegramWeeklyDigest) return;

        settings.TelegramDailyReminder = true;
        settings.TelegramStreakReminder = true;
        settings.UpdatedAt = now;
    }

    private async Task ReplyAsync(long chatId, TelegramMessage message)
    {
        var result = await _client.SendMessageAsync(chatId, message);
        if (result.Status is not TelegramSendStatus.Sent)
            _logger.LogWarning("Telegram reply was not sent: {Status}", result.Status);
    }
}

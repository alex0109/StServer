using Application.DTOs.Telegram;
using Application.Exceptions;
using Application.Interfaces;
using Application.Telegram;
using Domain.Entities;

namespace Application.Services;

public class TelegramLinkService : ITelegramLinkService
{
    private readonly ITelegramRepository _repo;
    private readonly ITelegramClient _client;
    private readonly IUserContext _user;
    private readonly TelegramOptions _options;
    private readonly TimeProvider _time;

    public TelegramLinkService(
        ITelegramRepository repo, ITelegramClient client, IUserContext user, TelegramOptions options, TimeProvider time)
    {
        _repo = repo;
        _client = client;
        _user = user;
        _options = options;
        _time = time;
    }

    private bool Available => _client.IsConfigured && !string.IsNullOrWhiteSpace(_options.BotUsername);

    public async Task<TelegramStatusDto> GetAsync()
    {
        var link = await _repo.GetLinkByUserAsync(_user.UserId);

        return new TelegramStatusDto
        {
            Available = Available,
            Connected = link is not null,
            Blocked = link?.BlockedAt is not null,
            LinkedAt = link?.LinkedAt,
        };
    }

    // Opening the link in Telegram sends "/start <token>" to the bot, which binds that chat to this user
    public async Task<TelegramLinkDto> CreateLinkAsync()
    {
        if (!Available) throw new BadRequestException("Telegram is not available");

        var userId = _user.UserId;
        var now = _time.GetUtcNow().UtcDateTime;
        var token = TelegramTokens.New();

        await _repo.DeleteOpenTokensAsync(userId);
        var row = new TelegramLinkToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = TelegramTokens.Hash(token),
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(_options.LinkMinutes),
        };
        await _repo.AddTokenAsync(row);
        await _repo.SaveChangesAsync();

        return new TelegramLinkDto
        {
            Url = $"https://t.me/{_options.BotUsername.TrimStart('@')}?start={token}",
            ExpiresAt = row.ExpiresAt,
        };
    }

    public async Task UnlinkAsync()
    {
        var link = await _repo.GetLinkByUserAsync(_user.UserId);
        if (link is null) return;

        _repo.RemoveLink(link);
        await _repo.DeleteOpenTokensAsync(_user.UserId);
        await _repo.SaveChangesAsync();
    }
}

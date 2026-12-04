using System.Collections.Concurrent;
using System.Text.Json;
using Application.Interfaces;
using Application.Telegram;

namespace E2ETests;

// Stands in for the Bot API in every test host: nothing ever reaches Telegram. Tests read what was sent
// to their own chat ids and choose how a chat answers
public sealed class FakeTelegramClient : ITelegramClient
{
    public const string Secret = "test-webhook-secret-0123456789abcdefghij";

    private readonly ConcurrentDictionary<long, ConcurrentQueue<TelegramMessage>> _sent = new();
    private readonly ConcurrentDictionary<long, TelegramSendResult> _answers = new();

    public bool IsConfigured => true;

    public bool VerifyWebhookSecret(string? secret) => secret == Secret;

    public IReadOnlyList<TelegramMessage> SentTo(long chatId) =>
        _sent.TryGetValue(chatId, out var messages) ? messages.ToList() : [];

    // How Telegram answers messages to this chat from now on
    public void AnswerFor(long chatId, TelegramSendResult result) => _answers[chatId] = result;

    public Task<TelegramSendResult> SendMessageAsync(long chatId, TelegramMessage message, CancellationToken ct = default)
    {
        var result = _answers.GetValueOrDefault(chatId, TelegramSendResult.Sent);
        if (result.Status == TelegramSendStatus.Sent) _sent.GetOrAdd(chatId, _ => new()).Enqueue(message);
        return Task.FromResult(result);
    }

    public Task AnswerCallbackAsync(string callbackId, string? text = null, CancellationToken ct = default) => Task.CompletedTask;

    public Task<bool> SetWebhookAsync(string url, CancellationToken ct = default) => Task.FromResult(true);

    public Task<IReadOnlyList<JsonElement>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<JsonElement>>([]);
}

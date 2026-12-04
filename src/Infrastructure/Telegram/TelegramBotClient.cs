using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Application.Interfaces;
using Application.Telegram;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Telegram;

// The few Bot API calls the app needs, over plain HTTP. The token is part of every URL, so the HTTP client
// of this class logs nothing and errors are logged without the address
public sealed class TelegramBotClient : ITelegramClient
{
    public const string HttpClientName = "Telegram";

    private const string ApiBase = "https://api.telegram.org";

    private static readonly string[] AllowedUpdates = ["message", "callback_query", "my_chat_member"];

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TelegramSettings _settings;
    private readonly ILogger<TelegramBotClient> _logger;

    public TelegramBotClient(IHttpClientFactory httpClientFactory, TelegramSettings settings, ILogger<TelegramBotClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _settings = settings;
        _logger = logger;
    }

    public bool IsConfigured => _settings.IsComplete;

    public bool VerifyWebhookSecret(string? secret)
    {
        if (_settings.WebhookSecret is null || string.IsNullOrEmpty(secret)) return false;

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(_settings.WebhookSecret));
    }

    public async Task<TelegramSendResult> SendMessageAsync(long chatId, TelegramMessage message, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["chat_id"] = chatId,
            ["text"] = message.Text,
            ["link_preview_options"] = new JsonObject { ["is_disabled"] = true },
        };

        if (message.Buttons.Count > 0)
        {
            var row = new JsonArray();
            foreach (var button in message.Buttons)
            {
                var item = new JsonObject { ["text"] = button.Text };
                if (button.Url is not null) item["url"] = button.Url;
                if (button.CallbackData is not null) item["callback_data"] = button.CallbackData;
                row.Add(item);
            }
            body["reply_markup"] = new JsonObject { ["inline_keyboard"] = new JsonArray(row) };
        }

        var (status, response) = await CallAsync("sendMessage", body, ct);
        return ToResult(status, response);
    }

    public async Task AnswerCallbackAsync(string callbackId, string? text = null, CancellationToken ct = default)
    {
        var body = new JsonObject { ["callback_query_id"] = callbackId };
        if (text is not null) body["text"] = text;
        await CallAsync("answerCallbackQuery", body, ct);
    }

    public async Task<bool> SetWebhookAsync(string url, CancellationToken ct = default)
    {
        if (_settings.WebhookSecret is null) return false;

        var body = new JsonObject
        {
            ["url"] = url,
            ["secret_token"] = _settings.WebhookSecret,
            ["allowed_updates"] = new JsonArray(AllowedUpdates.Select(x => (JsonNode)x!).ToArray()),
        };

        var (status, response) = await CallAsync("setWebhook", body, ct);
        return status is HttpStatusCode.OK
               && response is { } root
               && root.TryGetProperty("ok", out var ok)
               && ok.ValueKind == JsonValueKind.True;
    }

    public async Task<IReadOnlyList<JsonElement>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["offset"] = offset,
            ["timeout"] = timeoutSeconds,
            ["allowed_updates"] = new JsonArray(AllowedUpdates.Select(x => (JsonNode)x!).ToArray()),
        };

        var (_, response) = await CallAsync("getUpdates", body, ct);
        if (response is not { } root || !root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
            return [];

        return result.EnumerateArray().Select(x => x.Clone()).ToList();
    }

    private async Task<(HttpStatusCode? Status, JsonElement? Body)> CallAsync(string method, JsonObject body, CancellationToken ct)
    {
        if (_settings.BotToken is null) return (null, null);

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.PostAsJsonAsync($"{ApiBase}/bot{_settings.BotToken}/{method}", body, ct);
            var text = await response.Content.ReadAsStringAsync(ct);

            JsonElement? parsed = null;
            try
            {
                using var document = JsonDocument.Parse(text);
                parsed = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                // A proxy's error page: the status alone tells what happened
            }

            if (!response.IsSuccessStatusCode)
                _logger.LogWarning("Telegram {Method} answered {Status}: {Description}", method, (int)response.StatusCode, Description(parsed));

            return (response.StatusCode, parsed);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // The message of these exceptions never holds the address, so the token stays out of the log
            _logger.LogWarning("Telegram {Method} failed: {Error}", method, exception.GetType().Name);
            return (null, null);
        }
    }

    private static TelegramSendResult ToResult(HttpStatusCode? status, JsonElement? body)
    {
        if (status is HttpStatusCode.OK) return TelegramSendResult.Sent;

        var description = Description(body) ?? "";
        return status switch
        {
            HttpStatusCode.Forbidden => new TelegramSendResult(TelegramSendStatus.Blocked),
            HttpStatusCode.TooManyRequests => new TelegramSendResult(TelegramSendStatus.RateLimited, RetryAfter(body)),
            // A chat that no longer exists is as good as a blocked bot
            HttpStatusCode.BadRequest when description.Contains("chat not found", StringComparison.OrdinalIgnoreCase)
                => new TelegramSendResult(TelegramSendStatus.Blocked),
            HttpStatusCode.BadRequest => new TelegramSendResult(TelegramSendStatus.Rejected),
            _ => new TelegramSendResult(TelegramSendStatus.Failed),
        };
    }

    private static TimeSpan? RetryAfter(JsonElement? body) =>
        body is { } root
        && root.TryGetProperty("parameters", out var parameters)
        && parameters.TryGetProperty("retry_after", out var seconds)
        && seconds.TryGetInt32(out var value)
            ? TimeSpan.FromSeconds(value)
            : null;

    private static string? Description(JsonElement? body) =>
        body is { } root && root.TryGetProperty("description", out var description) && description.ValueKind == JsonValueKind.String
            ? description.GetString()
            : null;
}

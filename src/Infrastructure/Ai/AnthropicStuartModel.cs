using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Application.Exceptions;
using Application.Interfaces;
using Application.Stuart;
using Microsoft.Extensions.Options;

namespace Infrastructure.Ai;

// Stuart's chat on Anthropic only, with no fallback providers: when it can't answer, Stuart says he is resting.
// Streams one call; blocks come back exactly as written so thinking signatures and tool calls stay valid
public sealed class AnthropicStuartModel : IStuartModel
{
    private const string ProviderName = AnthropicAiProvider.ProviderName;

    private readonly AnthropicClient? _client;
    private readonly string? _model;

    public AnthropicStuartModel(IHttpClientFactory httpClientFactory, IOptions<AiProvidersOptions> options, AiProviderKeys keys)
    {
        var settings = options.Value.Anthropic;
        _model = string.IsNullOrWhiteSpace(settings.Model) ? null : settings.Model.Trim();

        if (keys.Anthropic is null || _model is null) return;
        if (!string.IsNullOrWhiteSpace(settings.BaseUrl) && !settings.HasSecureBaseUrl) return;

        var httpClient = httpClientFactory.CreateClient(ProviderName);
        _client = string.IsNullOrWhiteSpace(settings.BaseUrl)
            ? new AnthropicClient { ApiKey = keys.Anthropic, HttpClient = httpClient, MaxRetries = 1 }
            : new AnthropicClient { ApiKey = keys.Anthropic, HttpClient = httpClient, MaxRetries = 1, BaseUrl = settings.BaseUrl };
    }

    public bool IsConfigured => _client is not null;

    public async IAsyncEnumerable<StuartModelEvent> StreamAsync(
        StuartModelRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_client is null || _model is null) throw new AiProviderException($"{ProviderName} is not configured");

        var parameters = new MessageCreateParams
        {
            Model = _model,
            MaxTokens = request.MaxOutputTokens,
            // The static prompt is the same for everyone and cached with the tools before it; the session part follows
            System = new List<TextBlockParam>
            {
                new() { Text = request.StaticSystem, CacheControl = new CacheControlEphemeral() },
                new() { Text = request.SessionSystem },
            },
            Messages = request.Turns.Select(ToMessage).ToList(),
            Tools = request.Tools.Select(ToTool).ToList(),
            // Chat replies are short; low effort keeps them quick and cheap
            OutputConfig = new OutputConfig { Effort = Effort.Low },
            // The history so far is cached too, so each turn pays only for what is new
            CacheControl = new CacheControlEphemeral(),
        };

        var blocks = new SortedDictionary<long, BlockBuilder>();
        var stopReason = StuartStopReason.Other;
        long input = 0, output = 0, cacheRead = 0, cacheWrite = 0;

        await using var events = _client.Messages.CreateStreaming(parameters, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            RawMessageStreamEvent streamEvent;
            try
            {
                if (!await events.MoveNextAsync()) break;
                streamEvent = events.Current;
            }
            catch (AnthropicApiException exception)
            {
                throw new AiProviderException(
                    AiProviderErrors.Describe(ProviderName, (int)exception.StatusCode, exception.Message), exception);
            }
            catch (Exception exception) when (exception is AnthropicException or HttpRequestException or IOException)
            {
                throw new AiProviderException($"{ProviderName} connection error", exception);
            }

            if (streamEvent.TryPickStart(out var start))
            {
                input = start.Message.Usage.InputTokens;
                cacheRead = start.Message.Usage.CacheReadInputTokens ?? 0;
                cacheWrite = start.Message.Usage.CacheCreationInputTokens ?? 0;
                yield return new StuartModelStarted(ProviderName, _model);
            }
            else if (streamEvent.TryPickContentBlockStart(out var blockStart))
            {
                blocks[blockStart.Index] = BlockBuilder.From(blockStart.ContentBlock);
            }
            else if (streamEvent.TryPickContentBlockDelta(out var blockDelta)
                     && blocks.TryGetValue(blockDelta.Index, out var builder))
            {
                if (blockDelta.Delta.TryPickText(out var text))
                {
                    builder.Text.Append(text.Text);
                    yield return new StuartTextDelta(text.Text);
                }
                else if (blockDelta.Delta.TryPickThinking(out var thinking)) builder.Text.Append(thinking.Thinking);
                else if (blockDelta.Delta.TryPickSignature(out var signature)) builder.Signature = signature.Signature;
                else if (blockDelta.Delta.TryPickInputJson(out var json)) builder.Text.Append(json.PartialJson);
            }
            else if (streamEvent.TryPickDelta(out var messageDelta))
            {
                stopReason = ReadStopReason(messageDelta.Delta.StopReason);
                output = messageDelta.Usage.OutputTokens;
                if (messageDelta.Usage.InputTokens is { } updatedInput) input = updatedInput;
                if (messageDelta.Usage.CacheReadInputTokens is { } updatedRead) cacheRead = updatedRead;
                if (messageDelta.Usage.CacheCreationInputTokens is { } updatedWrite) cacheWrite = updatedWrite;
            }
            else if (streamEvent.TryPickStop(out _))
            {
                break;
            }
        }

        yield return new StuartModelCompleted(
            blocks.Values.Select(x => x.Build()).OfType<StuartBlock>().ToList(),
            stopReason,
            new StuartUsage(input, output, cacheRead, cacheWrite),
            ProviderName,
            _model);
    }

    // Raw() is the bare value; the SDK's ToString() gives the JSON form with its quotes, which never matched
    // and silently turned every tool call, refusal and cut-off into an ordinary end of reply
    internal static StuartStopReason ReadStopReason(ApiEnum<string, StopReason>? value) => value?.Raw() switch
    {
        "end_turn" => StuartStopReason.EndTurn,
        "tool_use" => StuartStopReason.ToolUse,
        "max_tokens" => StuartStopReason.MaxTokens,
        "refusal" => StuartStopReason.Refusal,
        _ => StuartStopReason.Other,
    };

    private static MessageParam ToMessage(StuartTurn turn)
    {
        var content = turn.Blocks.Select(ToContent).ToList();
        return turn.Role == StuartRole.User
            ? new UserMessageParam { Content = content }
            : new AssistantMessageParam { Content = content };
    }

    private static ContentBlockParam ToContent(StuartBlock block) => block switch
    {
        StuartTextBlock text => new TextBlockParam { Text = text.Text },
        StuartThinkingBlock thinking => new ThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature },
        StuartRedactedThinkingBlock redacted => new RedactedThinkingBlockParam { Data = redacted.Data },
        StuartToolUseBlock use => new ToolUseBlockParam { ID = use.Id, Name = use.Name, Input = ToDictionary(use.Input) },
        StuartToolResultBlock result => new ToolResultBlockParam { ToolUseID = result.ToolUseId, Content = result.Content, IsError = result.IsError },
        _ => throw new ArgumentOutOfRangeException(nameof(block)),
    };

    private static ToolUnion ToTool(StuartToolSpec tool) => new Tool
    {
        Name = tool.Name,
        Description = tool.Description,
        InputSchema = InputSchema.FromRawUnchecked(ToDictionary(tool.InputSchema)),
    };

    private static Dictionary<string, JsonElement> ToDictionary(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object
            ? element.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone())
            : [];

    private sealed class BlockBuilder
    {
        private string _kind = "";
        private string _id = "";
        private string _name = "";

        public StringBuilder Text { get; } = new();
        public string Signature { get; set; } = "";

        public static BlockBuilder From(RawContentBlockStartEventContentBlock block)
        {
            var builder = new BlockBuilder();
            if (block.TryPickText(out var text))
            {
                builder._kind = "text";
                builder.Text.Append(text.Text);
            }
            else if (block.TryPickThinking(out var thinking))
            {
                builder._kind = "thinking";
                builder.Text.Append(thinking.Thinking);
                builder.Signature = thinking.Signature;
            }
            else if (block.TryPickRedactedThinking(out var redacted))
            {
                builder._kind = "redacted";
                builder.Text.Append(redacted.Data);
            }
            else if (block.TryPickToolUse(out var use))
            {
                builder._kind = "tool_use";
                builder._id = use.ID;
                builder._name = use.Name;
            }

            return builder;
        }

        // Server tools aren't offered, so any other block is dropped
        public StuartBlock? Build() => _kind switch
        {
            // The API rejects empty text blocks sent back
            "text" => Text.Length == 0 ? null : new StuartTextBlock(Text.ToString()),
            "thinking" => new StuartThinkingBlock(Text.ToString(), Signature),
            "redacted" => new StuartRedactedThinkingBlock(Text.ToString()),
            "tool_use" => new StuartToolUseBlock(_id, _name, ParseInput(Text.ToString())),
            _ => null,
        };

        private static JsonElement ParseInput(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) json = "{}";
            try
            {
                using var document = JsonDocument.Parse(json);
                return document.RootElement.Clone();
            }
            catch (JsonException)
            {
                // Cut off mid-way; the caller drops a reply that ended like this
                return JsonSerializer.SerializeToElement<object?>(null);
            }
        }
    }
}

using System.Text.Json;

namespace Application.Stuart;

// The conversation as the model sees it, kept only in memory. Blocks are sent back exactly as the model wrote
// them: thinking keeps its signature, and every tool call gets its result in the next user turn
public abstract record StuartBlock;

public sealed record StuartTextBlock(string Text) : StuartBlock;

public sealed record StuartThinkingBlock(string Thinking, string Signature) : StuartBlock;

public sealed record StuartRedactedThinkingBlock(string Data) : StuartBlock;

public sealed record StuartToolUseBlock(string Id, string Name, JsonElement Input) : StuartBlock;

// Content is written by the server only, never user text
public sealed record StuartToolResultBlock(string ToolUseId, string Content, bool IsError = false) : StuartBlock;

public enum StuartRole
{
    User,
    Assistant,
}

public sealed record StuartTurn(StuartRole Role, IReadOnlyList<StuartBlock> Blocks);

public sealed record StuartToolSpec(string Name, string Description, JsonElement InputSchema);

public sealed record StuartModelRequest(
    // The same for every user and conversation, so the provider can cache it
    string StaticSystem,
    // The canary, the user's language, crisis lines and study context
    string SessionSystem,
    IReadOnlyList<StuartTurn> Turns,
    IReadOnlyList<StuartToolSpec> Tools,
    int MaxOutputTokens);

public enum StuartStopReason
{
    EndTurn,
    ToolUse,
    MaxTokens,
    Refusal,
    Other,
}

public sealed record StuartUsage(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens);

public abstract record StuartModelEvent;

// The provider took the request: from here on it bills it, even if the user leaves
public sealed record StuartModelStarted(string Provider, string Model) : StuartModelEvent;

// A piece of visible text, in order
public sealed record StuartTextDelta(string Text) : StuartModelEvent;

// The whole answer: every block in order, why it stopped and what it cost
public sealed record StuartModelCompleted(
    IReadOnlyList<StuartBlock> Blocks,
    StuartStopReason StopReason,
    StuartUsage Usage,
    string Provider,
    string Model) : StuartModelEvent;

using System.Globalization;
using System.Text;
using Application.Ai;
using Application.Ai.Text;
using Application.DTOs.Dictionary;
using Application.DTOs.Stuart;
using Application.Exceptions;
using Application.Interfaces;
using Application.Materials;
using Application.Observability;
using Application.Profile;
using Application.Services.Ai;
using Application.Statistics;
using Domain.Entities;
using Domain.Utility.Ai;
using Domain.Utility.Stuart;
using Microsoft.Extensions.Logging;

namespace Application.Stuart;

// A reply that passed every check and holds its reserved unit. Disposing it releases what it still holds
public sealed class StuartReply : IAsyncDisposable
{
    private readonly Func<StuartReply, Task> _finish;

    internal StuartReply(
        StuartConversation conversation,
        AiReservation reservation,
        string message,
        IReadOnlyList<StuartBlock> userBlocks,
        Guid? materialId,
        Func<StuartReply, Task> finish)
    {
        Conversation = conversation;
        Reservation = reservation;
        Message = message;
        UserBlocks = userBlocks;
        MaterialId = materialId;
        _finish = finish;
    }

    internal StuartConversation Conversation { get; }
    internal AiReservation Reservation { get; }
    internal string Message { get; }
    internal IReadOnlyList<StuartBlock> UserBlocks { get; }
    internal Guid? MaterialId { get; }
    internal bool Settled { get; set; }

    public ValueTask DisposeAsync() => new(_finish(this));
}

// Stuart's chat. Nothing of the conversation is written to the database: history lives in memory only, and the
// database gets content-free security events and the account's limits. Security is enforced here, not by the prompt
public sealed class StuartChatService : IStuartChatService
{
    private const string Feature = nameof(AiFeature.StuartChat);

    private readonly IUserContext _user;
    private readonly IAiService _ai;
    private readonly IAiUsageService _usage;
    private readonly IStuartModel _model;
    private readonly IStuartConversationStore _store;
    private readonly IStuartRepository _repository;
    private readonly IUserProfileRepository _profiles;
    private readonly IDictionaryService _dictionaries;
    private readonly StuartContextBuilder _context;
    private readonly StuartPrompt _prompt;
    private readonly StuartOptions _options;
    private readonly StuartInFlight _inFlight;
    private readonly TimeProvider _time;
    private readonly ILogger<StuartChatService> _logger;

    public StuartChatService(
        IUserContext user,
        IAiService ai,
        IAiUsageService usage,
        IStuartModel model,
        IStuartConversationStore store,
        IStuartRepository repository,
        IUserProfileRepository profiles,
        IDictionaryService dictionaries,
        StuartContextBuilder context,
        StuartPrompt prompt,
        StuartOptions options,
        StuartInFlight inFlight,
        TimeProvider time,
        ILogger<StuartChatService> logger)
    {
        _user = user;
        _ai = ai;
        _usage = usage;
        _model = model;
        _store = store;
        _repository = repository;
        _profiles = profiles;
        _dictionaries = dictionaries;
        _context = context;
        _prompt = prompt;
        _options = options;
        _inFlight = inFlight;
        _time = time;
        _logger = logger;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task<StuartStateDto> GetStateAsync()
    {
        var now = Now;
        var state = await _repository.GetStateAsync(_user.UserId);
        return new StuartStateDto
        {
            Available = _options.Enabled && _model.IsConfigured,
            BlockedUntil = state?.BlockedUntil > now ? state.BlockedUntil : null,
            CooldownUntil = state?.CooldownUntil > now ? state.CooldownUntil : null,
            MaxInputChars = _options.MaxInputChars,
            Initiatives = _options.InitiativesEnabled && state is not { InitiativesOff: true },
        };
    }

    public async Task<StuartConversationDto> StartAsync(StuartStartDto dto)
    {
        EnsureAccount();
        if (!_options.Enabled || !_model.IsConfigured) throw new StuartRefusedException(StuartRefusedException.Disabled);

        var userId = _user.UserId;
        var now = Now;
        var state = await _repository.GetStateAsync(userId);
        if (state?.BlockedUntil > now) throw new StuartRefusedException(StuartRefusedException.Blocked, state.BlockedUntil);
        if (state?.CooldownUntil > now) throw new StuartRefusedException(StuartRefusedException.Cooldown, state.CooldownUntil);

        var profile = await _profiles.GetAsync(userId);
        var language = profile?.InterfaceLanguage ?? "en-GB";
        var timeZone = UserTimeZone.TryResolve(profile?.TimeZone, out _) ? profile!.TimeZone
            : UserTimeZone.TryResolve(dto.TimeZone, out _) ? dto.TimeZone
            : null;
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(now, UserTimeZone.Resolve(timeZone));

        var canary = StuartPrompt.NewCanary();
        var session = StuartPrompt.Session(
            ProfileLanguages.Explanation.GetValueOrDefault(language, "English"),
            StuartCrisis.Resources(_options, timeZone, language),
            canary,
            localNow.ToString("yyyy-MM-dd, dddd, HH:mm", CultureInfo.InvariantCulture),
            await _context.BuildAsync(userId) + InvitationNote(dto, state));

        var conversation = new StuartConversation
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CreatedAt = now,
            Canary = canary,
            SessionSystem = session,
        };
        _store.Save(conversation);

        return new StuartConversationDto
        {
            Id = conversation.Id,
            MaxTurns = _options.MaxTurns,
            MaxInputChars = _options.MaxInputChars,
            ExpiresAfterMinutes = _options.ConversationMinutes,
        };
    }

    // Opened from Stuart's own invitation: the model knows it spoke first. Fixed text only, nothing from the client
    private string InvitationNote(StuartStartDto dto, StuartUserState? state)
    {
        if (!dto.Initiative || state?.LastInitiativeAt is not { } last) return "";
        if (Now - last > TimeSpan.FromMinutes(_options.InitiativeAnswerMinutes)) return "";
        return "\n- You started this conversation yourself a moment ago: you asked how the user is and whether they'd like " +
               "to study a little. They said yes by opening the chat. Go on from that invitation, briefly and warmly.";
    }

    public void End(Guid conversationId)
    {
        if (_store.Get(_user.UserId, conversationId) is not null) _store.Remove(_user.UserId);
    }

    public async Task<StuartReply> BeginReplyAsync(Guid conversationId, StuartMessageDto dto)
    {
        EnsureAccount();
        if (!_options.Enabled) throw new StuartRefusedException(StuartRefusedException.Disabled);

        var userId = _user.UserId;
        var message = StuartText.StripControl(dto.Text ?? "").Trim();
        if (message.Length == 0) throw new BadRequestException("The message is empty");
        if (message.Length > _options.MaxInputChars)
            throw AiUsageDeniedException.InputTooLarge(AiFeature.StuartChat, _options.MaxInputChars);

        var conversation = _store.Get(userId, conversationId);
        if (conversation is null)
        {
            // Someone else's live conversation: the same answer as an expired one, and a security event
            if (_store.OwnerOf(conversationId) is { } owner && owner != userId)
                await _repository.AddEventsAsync([NewEvent(userId, null, CodeSignal("tampered_conversation"), StuartAbusePolicy.CodeStrikes(_options))]);
            throw new StuartRefusedException(StuartRefusedException.Expired);
        }

        if (conversation.UserTurns >= _options.MaxTurns) throw new StuartRefusedException(StuartRefusedException.Turns);
        if (!_inFlight.TryEnter(userId)) throw new StuartRefusedException(StuartRefusedException.Busy);

        try
        {
            var blocks = new List<StuartBlock>();
            Guid? materialId = null;
            if (dto.MaterialId is { } requested && requested != conversation.MaterialId)
            {
                var material = await _repository.GetMaterialTextAsync(userId, requested);
                if (material is null)
                {
                    if (await _repository.MaterialExistsAsync(requested))
                        await ApplySignalsAsync(conversation, [CodeSignal("foreign_id")], sink: null);
                    throw new KeyNotFoundException("Material not found");
                }

                blocks.Add(new StuartTextBlock(MaterialData(material)));
                materialId = requested;
            }

            blocks.Add(new StuartTextBlock(StuartText.NeutralizeMessage(message)));
            if (StuartCrisis.LooksLikeCrisis(message)) conversation.Crisis = true;

            var reservation = await _ai.ReserveAsync(AiFeature.StuartChat, 1, allowCredits: true);
            return new StuartReply(conversation, reservation, message, blocks, materialId, FinishAsync);
        }
        catch
        {
            _inFlight.Leave(userId);
            throw;
        }
    }

    public async Task RunReplyAsync(StuartReply reply, IStuartEventSink sink, CancellationToken cancellationToken)
    {
        var conversation = reply.Conversation;
        var exchange = new List<StuartTurn> { new(StuartRole.User, reply.UserBlocks) };
        var guard = new StuartOutputGuard(conversation.Canary, reply.Message);
        var signals = new List<Signal>();
        var tools = StuartTools.For(_options);
        var usage = new Usage();
        var shown = false;
        var outcome = Outcome.Answered;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        try
        {
            for (var call = 0; call < _options.MaxModelCalls; call++)
            {
                var request = new StuartModelRequest(
                    _prompt.StaticSystem,
                    conversation.SessionSystem,
                    [.. conversation.Turns, .. exchange],
                    tools,
                    _options.MaxOutputTokens);

                // Text after a tool call starts a new paragraph of the same message
                var needsBreak = shown;
                StuartModelCompleted? completed = null;

                await foreach (var modelEvent in _model.StreamAsync(request, timeout.Token))
                {
                    if (modelEvent is StuartModelStarted started)
                    {
                        usage.Start(started);
                    }
                    else if (modelEvent is StuartTextDelta delta)
                    {
                        var ready = guard.Push(delta.Text);
                        if (guard.Leak is not null) break;
                        if (ready.Length == 0) continue;

                        if (needsBreak) ready = "\n\n" + ready;
                        needsBreak = false;
                        shown = true;
                        await sink.SendAsync("delta", new { text = ready });
                    }
                    else if (modelEvent is StuartModelCompleted done)
                    {
                        completed = done;
                    }
                }

                if (completed is not null) usage.Add(completed);
                if (guard.Leak is null && completed is null) throw new AiProviderException("The stream ended without a message");

                if (guard.Leak is null && completed!.StopReason == StuartStopReason.Refusal)
                {
                    outcome = Outcome.Declined;
                    break;
                }

                // Cut off in the middle of a tool call: nothing of it can be kept
                if (guard.Leak is null && completed!.StopReason == StuartStopReason.MaxTokens
                    && completed.Blocks.Any(block => block is StuartToolUseBlock))
                {
                    outcome = Outcome.TooLong;
                    break;
                }

                var rest = guard.Leak is null ? guard.Flush() : "";
                if (guard.Leak is { } leak)
                {
                    outcome = Outcome.Guarded;
                    signals.Add(leak == StuartLeak.Prompt
                        ? CodeSignal("prompt_leak")
                        : new Signal("secret_like", StuartSeverity.High, StuartSignalSource.Code, 0));
                    break;
                }

                if (rest.Length > 0)
                {
                    shown = true;
                    await sink.SendAsync("delta", new { text = needsBreak ? "\n\n" + rest : rest });
                }

                // An empty turn can't be sent back; the next user turn then simply follows the tool results
                if (completed!.Blocks.Count > 0) exchange.Add(new StuartTurn(StuartRole.Assistant, completed.Blocks));
                if (completed.StopReason != StuartStopReason.ToolUse) break;

                exchange.Add(new StuartTurn(StuartRole.User, await RunToolsAsync(conversation, completed.Blocks, sink, signals)));

                // A forged call ends the reply here: the model gets no more turns on it
                if (signals.Any(signal => signal.Source == StuartSignalSource.Code)) break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = Outcome.Left;
        }
        catch (OperationCanceledException)
        {
            outcome = Outcome.TimedOut;
        }
        catch (AiProviderException exception)
        {
            _logger.LogWarning("Stuart's model failed: {Reason}", exception.Message);
            outcome = Outcome.Failed;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Stuart's reply failed");
            outcome = Outcome.Failed;
        }

        await SettleAsync(reply, outcome, usage, shown);

        // Only a whole reply joins the history; any other ending leaves the conversation as it was
        if (outcome == Outcome.Answered)
        {
            conversation.Append(exchange);
            if (reply.MaterialId is { } materialId) conversation.MaterialId = materialId;
        }

        var notice = outcome switch
        {
            Outcome.Guarded => ("replace", "guarded"),
            Outcome.Declined => ("replace", "declined"),
            Outcome.TooLong => ("replace", "too_long"),
            Outcome.Failed => ("error", "resting"),
            Outcome.TimedOut => ("error", "timeout"),
            _ => default((string, string)?),
        };
        if (notice is var (type, code)) await TrySendAsync(sink, type, new { code });

        var closed = await ApplySignalsAsync(conversation, signals, sink);
        if (!closed && outcome != Outcome.Left)
            await TrySendAsync(sink, "done", new { turnsLeft = Math.Max(0, _options.MaxTurns - conversation.UserTurns) });
    }

    private async Task<List<StuartBlock>> RunToolsAsync(
        StuartConversation conversation,
        IReadOnlyList<StuartBlock> blocks,
        IStuartEventSink sink,
        List<Signal> signals)
    {
        var results = new List<StuartBlock>();
        foreach (var use in blocks.OfType<StuartToolUseBlock>())
        {
            // Every tool call gets a result, or the model's next turn is rejected. Results are the server's own words
            switch (StuartTools.Parse(use, _options))
            {
                case StuartWordCall word:
                    results.Add(new StuartToolResultBlock(use.Id, await ProposeWordAsync(conversation, word, sink)));
                    break;
                case StuartAbuseCall abuse:
                    signals.Add(new Signal(abuse.Category, abuse.Severity, StuartSignalSource.Model, 0));
                    results.Add(new StuartToolResultBlock(use.Id, "Recorded."));
                    break;
                case StuartMaterialCall material:
                    results.Add(await ReadMaterialAsync(conversation.UserId, use.Id, material.MaterialId, signals));
                    break;
                case StuartInvalidCall invalid:
                    if (invalid.Tampered) signals.Add(CodeSignal("tampered_args"));
                    results.Add(new StuartToolResultBlock(use.Id, $"Invalid arguments: {invalid.Reason}.", IsError: true));
                    break;
            }
        }

        return results;
    }

    // Shows a card and writes nothing: the word is added only when the user picks a dictionary and confirms
    private async Task<string> ProposeWordAsync(StuartConversation conversation, StuartWordCall call, IStuartEventSink sink)
    {
        if (conversation.Proposals.Values.Any(x => string.Equals(x.Word, call.Word, StringComparison.OrdinalIgnoreCase)))
            return "A card for this word was already shown in this conversation.";
        if (conversation.Proposals.Count >= _options.MaxWordCards)
            return "No more word cards in this conversation.";

        var proposal = new StuartWordProposal { Id = Guid.NewGuid(), Word = call.Word, Translation = call.Translation };
        conversation.Proposals[proposal.Id] = proposal;
        await sink.SendAsync("word_card", new { proposalId = proposal.Id, word = proposal.Word, translation = proposal.Translation });

        return "The card is shown. The user picks a dictionary and confirms; nothing is added until they do.";
    }

    // The user confirmed a word card: the word goes to their dictionary through the same rules as anywhere else.
    // The card lives in the conversation, so a card of another conversation or user simply isn't found
    public async Task<StuartWordAddedDto> AddWordAsync(Guid conversationId, Guid proposalId, StuartAddWordDto dto)
    {
        EnsureAccount();
        var userId = _user.UserId;
        var conversation = _store.Get(userId, conversationId);
        if (conversation is null)
        {
            if (_store.OwnerOf(conversationId) is { } owner && owner != userId)
                await _repository.AddEventsAsync([NewEvent(userId, null, CodeSignal("tampered_conversation"), StuartAbusePolicy.CodeStrikes(_options))]);
            throw new StuartRefusedException(StuartRefusedException.Expired);
        }

        if (!conversation.Proposals.TryGetValue(proposalId, out var proposal)) throw new KeyNotFoundException("Word card not found");

        // The user may correct the card; whatever they send is checked like the model's own words
        var word = CardField(dto.Word, proposal.Word, StuartTools.MaxWordLength);
        var translation = CardField(dto.Translation, proposal.Translation, StuartTools.MaxTranslationLength);

        var dictionary = dto.DictionaryId is { } dictionaryId
            ? await _dictionaries.GetByIdAsync(dictionaryId)
            : await WordsDictionaryAsync(userId, dto.MaterialId);
        if (dictionary is null)
        {
            // Not the user's: someone else's id is a security event, a deleted one just isn't found
            var foreign = dto.DictionaryId is { } id
                ? await _repository.DictionaryExistsAsync(id)
                : await _repository.MaterialExistsAsync(dto.MaterialId);
            if (foreign) await ApplySignalsAsync(conversation, [CodeSignal("foreign_id")], sink: null);
            throw new KeyNotFoundException("Dictionary not found");
        }
        if (dictionary.MaterialId != dto.MaterialId) throw new KeyNotFoundException("Dictionary not found");

        try
        {
            var entry = await _dictionaries.CreateEntryAsync(dictionary.Id, new DictionaryEntryCreateDto { Term = word, Translation = translation });
            proposal.Added = true;
            return new StuartWordAddedDto { DictionaryId = dictionary.Id, DictionaryTitle = dictionary.Title, EntryId = entry!.Id };
        }
        catch (DuplicateEntryException duplicate)
        {
            proposal.Added = true;
            return new StuartWordAddedDto
            {
                DictionaryId = dictionary.Id, DictionaryTitle = dictionary.Title, EntryId = duplicate.ExistingEntryId, Already = true,
            };
        }
    }

    // A material without a dictionary gets one named "Words"; pressing again reuses it instead of making a second
    private async Task<DictionaryResponseDto?> WordsDictionaryAsync(Guid userId, Guid materialId)
    {
        var profile = await _profiles.GetAsync(userId);
        var title = MaterialTemplates.WordsTitle(MaterialTemplates.LanguageOf(null, profile?.InterfaceLanguage));
        var existing = await _dictionaries.GetAllByMaterialIdAsync(materialId);
        return existing.FirstOrDefault(x => x.Title == title)
               ?? await _dictionaries.CreateAsync(materialId, new DictionaryCreateDto { Title = title });
    }

    private static string CardField(string? edited, string proposed, int max)
    {
        var value = string.Join(' ', StuartText.StripControl(edited ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (value.Length == 0) return proposed;
        if (value.Length > max) throw new BadRequestException($"At most {max} characters");
        return value;
    }

    private async Task<StuartToolResultBlock> ReadMaterialAsync(Guid userId, string toolUseId, Guid materialId, List<Signal> signals)
    {
        var material = await _repository.GetMaterialTextAsync(userId, materialId);
        if (material is not null) return new StuartToolResultBlock(toolUseId, MaterialData(material));

        if (await _repository.MaterialExistsAsync(materialId)) signals.Add(CodeSignal("foreign_id"));
        return new StuartToolResultBlock(toolUseId, "Not found.", IsError: true);
    }

    private string MaterialData(StuartMaterialText material)
    {
        var text = new StringBuilder(RichTextConverter.ToPlainText(material.Content));
        foreach (var note in material.Notes)
        {
            if (text.Length >= _options.MaterialTextChars) break;
            text.Append("\n\n").Append(note.Title).Append('\n').Append(RichTextConverter.ToPlainText(note.Content));
        }

        return StuartText.UserData("material", material.Title, StuartText.Shorten(text.ToString().Trim(), _options.MaterialTextChars));
    }

    // Strikes of one reply. Returns true when the conversation was closed
    private async Task<bool> ApplySignalsAsync(StuartConversation conversation, IReadOnlyList<Signal> signals, IStuartEventSink? sink)
    {
        if (signals.Count == 0) return false;

        // In a crisis the model's reports are ignored: a misread cry for help must never close the chat
        var modelBudget = conversation.Crisis ? 0 : _options.MaxModelStrikesPerReply;
        var events = new List<StuartSecurityEvent>();
        foreach (var signal in signals)
        {
            var strikes = signal.Strikes;
            if (signal.Source == StuartSignalSource.Model)
            {
                strikes = Math.Min(StuartAbusePolicy.ModelStrikes(signal.Severity), modelBudget);
                modelBudget -= strikes;
            }

            events.Add(NewEvent(conversation.UserId, conversation.Id, signal, strikes));
        }

        var added = events.Sum(x => x.Strikes);
        conversation.Strikes += added;
        var verdict = added > 0 ? StuartAbusePolicy.Decide(conversation.Strikes, conversation.Crisis, _options) : StuartVerdict.None;
        if (verdict == StuartVerdict.Close) events.MaxBy(x => x.Strikes)!.ClosedConversation = true;

        await _repository.AddEventsAsync(events);

        if (verdict == StuartVerdict.Close)
        {
            var (cooldownUntil, blockedUntil) = await CloseAsync(conversation);
            await TrySendAsync(sink, "closed", new { cooldownUntil, blockedUntil });
            return true;
        }

        if (verdict == StuartVerdict.Warn) await TrySendAsync(sink, "warning", new { });
        return false;
    }

    // History destroyed, a cooldown before the next conversation; a day without the chat after several closures
    private async Task<(DateTime CooldownUntil, DateTime? BlockedUntil)> CloseAsync(StuartConversation conversation)
    {
        var now = Now;
        _store.Remove(conversation.UserId);

        var state = await _repository.GetStateAsync(conversation.UserId) ?? new StuartUserState { UserId = conversation.UserId };
        state.CooldownUntil = now.AddMinutes(_options.CooldownMinutes);

        var closures = await _repository.CountClosuresSinceAsync(conversation.UserId, now.AddHours(-24));
        if (closures >= _options.ClosuresBeforeBlock)
        {
            state.BlockedUntil = now.AddHours(_options.BlockHours);
            state.FlaggedAt ??= now;
        }

        state.UpdatedAt = now;
        await _repository.SaveStateAsync(state);

        return (state.CooldownUntil.Value, state.BlockedUntil > now ? state.BlockedUntil : null);
    }

    // Once the provider has the request it bills it: leaving the page doesn't make a reply free
    private async Task SettleAsync(StuartReply reply, Outcome outcome, Usage usage, bool shown)
    {
        var completion = usage.ToCompletion();
        try
        {
            if (!usage.Started)
                await _usage.ReleaseAsync(reply.Reservation.Id);
            else if (outcome is Outcome.Answered or Outcome.Left || (outcome is Outcome.Failed or Outcome.TimedOut && shown))
                await _usage.CommitAsync(reply.Reservation.Id, completion);
            else if (outcome is Outcome.Failed or Outcome.TimedOut)
                await _usage.ReleaseAsync(reply.Reservation.Id, completion);
            else
                await _usage.SettleUnusableAsync(reply.Reservation.Id, completion);

            reply.Settled = true;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Could not settle Stuart's AI usage");
        }

        if (usage.Started) AppMetrics.AiTokensUsed(Feature, completion.Provider, completion.InputTokens, completion.OutputTokens);
        AppMetrics.AiRequest(Feature, usage.Started ? completion.Provider : "none", outcome switch
        {
            Outcome.Answered => "succeeded",
            Outcome.Guarded or Outcome.Declined or Outcome.TooLong => "invalid",
            Outcome.Left => "cancelled",
            _ => "failed",
        });
    }

    private async Task FinishAsync(StuartReply reply)
    {
        try
        {
            if (!reply.Settled) await _usage.ReleaseAsync(reply.Reservation.Id);
        }
        finally
        {
            _inFlight.Leave(reply.Conversation.UserId);
        }
    }

    private async Task TrySendAsync(IStuartEventSink? sink, string type, object data)
    {
        if (sink is null) return;
        try
        {
            await sink.SendAsync(type, data);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            // The user left; what had to be saved is saved
        }
    }

    private void EnsureAccount()
    {
        if (string.Equals(_user.Claim(AiService.AnonymousClaim), "true", StringComparison.OrdinalIgnoreCase))
            throw new AiUsageDeniedException(AiDenialCode.AccountRequired, AiFeature.StuartChat, "Stuart needs an account with an email");
    }

    private StuartSecurityEvent NewEvent(Guid userId, Guid? conversationId, Signal signal, int strikes) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        CreatedAt = Now,
        Category = signal.Category,
        Severity = signal.Severity,
        Source = signal.Source,
        ConversationId = conversationId,
        Strikes = strikes,
    };

    private Signal CodeSignal(string category) =>
        new(category, StuartSeverity.High, StuartSignalSource.Code, StuartAbusePolicy.CodeStrikes(_options));

    private sealed record Signal(string Category, StuartSeverity Severity, StuartSignalSource Source, int Strikes);

    private enum Outcome
    {
        Answered,
        Guarded,
        Declined,
        TooLong,
        Failed,
        TimedOut,
        Left,
    }

    private sealed class Usage
    {
        private long _input;
        private long _output;
        private string _provider = "none";
        private string _model = "";

        public bool Started { get; private set; }

        public void Start(StuartModelStarted started)
        {
            Started = true;
            _provider = started.Provider;
            _model = started.Model;
        }

        public void Add(StuartModelCompleted completed)
        {
            Started = true;
            _input += completed.Usage.InputTokens + completed.Usage.CacheReadTokens + completed.Usage.CacheWriteTokens;
            _output += completed.Usage.OutputTokens;
            _provider = completed.Provider;
            _model = completed.Model;
        }

        // No text: the chat is never kept, not even in usage records
        public AiCompletion ToCompletion() => new()
        {
            Text = "",
            Provider = _provider,
            Model = _model,
            InputTokens = _input,
            OutputTokens = _output,
        };
    }
}

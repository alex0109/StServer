using Domain.Entities;

namespace Application.Interfaces;

// Stuart's limits, content-free security events and the read-only study data the chat is built from
public interface IStuartRepository
{
    Task<StuartUserState?> GetStateAsync(Guid userId);
    Task SaveStateAsync(StuartUserState state);

    Task AddEventsAsync(IReadOnlyCollection<StuartSecurityEvent> events);
    Task<int> CountClosuresSinceAsync(Guid userId, DateTime since);

    // The user's materials, most recently studied first, with a few dictionaries each
    Task<List<StuartMaterialRow>> GetMaterialsAsync(Guid userId, int take, int dictionariesPerMaterial);

    // Text of one of the user's own materials; null when there is none with this id
    Task<StuartMaterialText?> GetMaterialTextAsync(Guid userId, Guid materialId);

    // Any account's material: an id of someone else's is a security event, not a typo
    Task<bool> MaterialExistsAsync(Guid materialId);
    Task<bool> DictionaryExistsAsync(Guid dictionaryId);

    // A daily review or streak reminder that reached the user by email or Telegram since a moment
    Task<bool> ReminderSentSinceAsync(Guid userId, DateTime since);

    // Accounts with a flag or a block still running, newest first, with their events since a moment
    Task<List<StuartFlaggedRow>> ListFlaggedAsync(DateTime now, DateTime eventsSince, int take);

    // Security events past their keeping time, and flags as old as them on accounts no longer blocked
    Task<int> DeleteEventsBeforeAsync(DateTime cutoff);
    Task<int> ClearFlagsBeforeAsync(DateTime cutoff, DateTime now);
}

public sealed record StuartMaterialRow(
    Guid Id,
    string Title,
    string Type,
    DateOnly? LastStudied,
    IReadOnlyList<StuartDictionaryRow> Dictionaries);

public sealed record StuartFlaggedRow(
    Guid UserId,
    DateTime? FlaggedAt,
    DateTime? BlockedUntil,
    DateTime? CooldownUntil,
    int Closures,
    IReadOnlyDictionary<string, int> Categories);

public sealed record StuartDictionaryRow(Guid Id, string Title, int Words);

public sealed record StuartMaterialText(Guid Id, string Title, System.Text.Json.JsonDocument? Content, IReadOnlyList<StuartNoteText> Notes);

public sealed record StuartNoteText(string Title, System.Text.Json.JsonDocument? Content);

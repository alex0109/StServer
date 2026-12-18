using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Domain.Entities;

// One run of the language level test. A guest's attempt has no user, only the hash of a token the guest keeps;
// signing in claims it. Questions come from the bank shipped with the app, so only their ids are stored here
public class LevelTestAttempt
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }

    // SHA-256 of the guest's token, hex; null for an attempt started by a signed-in user
    [MaxLength(64)]
    public string? TokenHash { get; set; }

    // A language code from ProfileLanguages, e.g. "nb"
    [MaxLength(8)]
    public required string Language { get; set; }

    // The bank's version when the attempt started; a newer bank still serves it from the ids it knows
    [MaxLength(16)]
    public required string BankVersion { get; set; }

    // Picks the questions and the order of their options, so the same attempt always shows the same
    public int Seed { get; set; }

    // The question on screen, the only one an answer is accepted for
    [MaxLength(32)]
    public string? CurrentItemId { get; set; }

    // Answers so far: item id, level, skill, topic, right or not (LevelTestAnswer in Application)
    public required JsonDocument Answers { get; set; }

    // Set when the test ends: the CEFR level, the neighbouring level it leans to, the ability on the test's
    // scale and the breakdown by skill and topic
    [MaxLength(4)]
    public string? Level { get; set; }
    [MaxLength(4)]
    public string? CloserTo { get; set; }
    public double? Ability { get; set; }
    public JsonDocument? Breakdown { get; set; }

    // The optional writing part, checked by AI: its level and the feedback. The text itself is not kept
    [MaxLength(4)]
    public string? WritingLevel { get; set; }
    public JsonDocument? Writing { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime? ClaimedAt { get; set; }
}

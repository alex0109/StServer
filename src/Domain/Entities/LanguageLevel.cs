using System.ComponentModel.DataAnnotations;

namespace Domain.Entities;

// How well a user knows one language, from their latest level test. One row per user and language.
// Read by features that adapt to the learner (the AI companion among them): Level is the CEFR level,
// CloserTo the neighbouring level it leans to, if any. "B1" + "B2" reads as "B1, closer to B2"
public class LanguageLevel
{
    public Guid UserId { get; set; }

    // A language code from ProfileLanguages, e.g. "en-GB" or "nb"
    [MaxLength(8)]
    public required string Language { get; set; }

    // A1, A2, B1, B2, C1 or C2
    [MaxLength(4)]
    public required string Level { get; set; }

    // A1–C2 next to Level, or null when the result sits in the middle of it
    [MaxLength(4)]
    public string? CloserTo { get; set; }

    // From the optional writing part of the same test; null when it was not done
    [MaxLength(4)]
    public string? WritingLevel { get; set; }

    // The test it came from; no FK, the attempt may be cleaned up later
    public Guid? AttemptId { get; set; }

    public DateTime MeasuredAt { get; set; }
}

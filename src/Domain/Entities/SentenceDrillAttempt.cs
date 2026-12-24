using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Domain.Utility.SentenceDrill;
using Domain.Utility.WordExercise;

namespace Domain.Entities;

// One AI-checked sentence drill, standalone: unlike a dictionary sentence check it has no session, no word
// entry and no spaced-repetition schedule. The id comes from the client, so sending the same attempt again
// gives the first result and is charged once. The task the learner answered is kept with the attempt, so the
// result can show it and the corrections can be counted among their recurring mistakes. Learner text is never logged
public class SentenceDrillAttempt
{
    public const int MaxAnswerLength = 400;

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public SentenceTaskType TaskType { get; set; }
    // The language the sentences are written in, an essay/explanation code such as "en-GB"
    [MaxLength(16)]
    public required string Language { get; set; }

    // The word task: the term to use (with its article folded in) and its translation
    [MaxLength(200)]
    public string? Word { get; set; }
    [MaxLength(200)]
    public string? Translation { get; set; }
    // The rule task: a code from RuleTaxonomy, so its corrections count with the same rule in essays
    [MaxLength(80)]
    public string? RuleCode { get; set; }
    // The situation task: the prompt the learner saw, kept only to show it again on the result
    [MaxLength(400)]
    public string? TaskText { get; set; }

    [MaxLength(MaxAnswerLength)]
    public required string Answer { get; set; }
    public WordCheckStatus Status { get; set; }
    public WordCheckVerdict? Verdict { get; set; }
    // What AI said: corrections with their place in the answer, a comment, an example
    public JsonDocument? Feedback { get; set; }
    public Guid? AiUsageId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

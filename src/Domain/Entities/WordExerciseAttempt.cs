using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Domain.Utility.Flashcard;
using Domain.Utility.WordExercise;

namespace Domain.Entities;

// One AI-checked sentence or definition. The id comes from the client: sending the same attempt again gives the
// first result and is charged once. The learner's text stays with them and goes with their account
public class WordExerciseAttempt
{
    public const int MaxAnswerLength = 300;

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid EntryId { get; set; }
    public Guid SessionId { get; set; }
    public FlashcardExercise Exercise { get; set; }
    public AnswerLanguage Language { get; set; }
    [MaxLength(MaxAnswerLength)]
    public required string Answer { get; set; }
    public WordCheckStatus Status { get; set; }
    public WordCheckVerdict? Verdict { get; set; }
    // What AI said: corrections with their place in the answer, a comment, a model definition
    public JsonDocument? Feedback { get; set; }
    public Guid? AiUsageId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

using Application.DTOs.Flashcard;
using Domain.Utility.Flashcard;
using Domain.Utility.WordExercise;

namespace Application.DTOs.WordExercise;

public class WordCheckRequestDto
{
    // Made by the client once per answer: sending it again gives the first result, charged once
    public Guid Id { get; set; }
    public Guid EntryId { get; set; }
    public FlashcardExercise Exercise { get; set; }
    // For a definition: the word's language or the learner's own
    public AnswerLanguage Language { get; set; }
    public string? Answer { get; set; }
    public int? DurationMs { get; set; }
}

// A red-pen mark, with where it is in the learner's answer (UTF-16 offsets, end exclusive)
public class WordCheckCorrectionDto
{
    public int Index { get; set; }
    public int Start { get; set; }
    public int End { get; set; }
    public required string Original { get; set; }
    public required string Correction { get; set; }
    public required string Explanation { get; set; }
    public required string Category { get; set; }
    public required string RuleCode { get; set; }
    public required string Severity { get; set; }
    // The card made from it, once asked for
    public Guid? QuestionId { get; set; }
}

public class WordCheckResponseDto
{
    public Guid Id { get; set; }
    public FlashcardExercise Exercise { get; set; }
    public AnswerLanguage Language { get; set; }
    public required string Answer { get; set; }
    public WordCheckVerdict Verdict { get; set; }
    public List<WordCheckCorrectionDto> Corrections { get; set; } = [];
    public required string Comment { get; set; }
    public bool? WordUsed { get; set; }
    public bool? RightMeaning { get; set; }
    public string? Example { get; set; }
    public string? Missing { get; set; }
    public string? ModelDefinition { get; set; }
    // The schedule the answer gave the word; none when it was in the wrong language
    public FlashcardReviewResponseDto? Review { get; set; }
}

public class WordCheckCardDto
{
    public Guid QuestionId { get; set; }
    public Guid MaterialId { get; set; }
    public bool Created { get; set; }
}

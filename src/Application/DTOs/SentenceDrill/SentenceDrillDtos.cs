using Domain.Utility.SentenceDrill;
using Domain.Utility.WordExercise;

namespace Application.DTOs.SentenceDrill;

// A task the trainer issues, with no AI. The client shows it and sends it back with the answer to be checked,
// so the server keeps no half-finished task. A rule is sent as its code (the client has the labels); a situation
// as its key and the shown prompt
public class SentenceTaskDto
{
    public required SentenceTaskType TaskType { get; init; }
    public required string Language { get; init; }
    public required string LanguageName { get; init; }
    public string? Level { get; init; }

    // Word task: the term to use (article folded in) and its translation
    public string? Word { get; init; }
    public string? Translation { get; init; }

    // Rule task: a code from the taxonomy, the client localizes it
    public string? RuleCode { get; init; }

    // Situation task: the key (echoed back on check) and the prompt in the interface language
    public string? SituationKey { get; init; }
    public string? Prompt { get; init; }
}

public class SentenceDrillCheckRequestDto
{
    // Made by the client once per answer: sending it again gives the first result, charged once
    public Guid Id { get; set; }
    public SentenceTaskType TaskType { get; set; }
    public string Language { get; set; } = "";
    public string? Word { get; set; }
    public string? Translation { get; set; }
    public string? RuleCode { get; set; }
    // The situation's key; the English the model is told is looked up from it on the server, never trusted from here
    public string? SituationKey { get; set; }
    public string? TaskText { get; set; }
    public string? Answer { get; set; }
    public int? DurationMs { get; set; }
}

// A red-pen mark, with where it is in the learner's answer (UTF-16 offsets, end exclusive)
public class SentenceDrillCorrectionDto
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

public class SentenceDrillResponseDto
{
    public Guid Id { get; set; }
    public SentenceTaskType TaskType { get; set; }
    public required string Language { get; set; }
    public required string Answer { get; set; }
    public WordCheckVerdict Verdict { get; set; }
    public List<SentenceDrillCorrectionDto> Corrections { get; set; } = [];
    public required string Comment { get; set; }
    // Only the word task fills these in
    public bool? WordUsed { get; set; }
    public bool? RightMeaning { get; set; }
    public string? Example { get; set; }
}

public class SentenceDrillCardDto
{
    public Guid QuestionId { get; set; }
    public Guid MaterialId { get; set; }
    public bool Created { get; set; }
}

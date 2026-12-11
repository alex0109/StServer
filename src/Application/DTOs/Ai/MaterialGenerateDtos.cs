using Application.DTOs.Material;

namespace Application.DTOs.Ai;

public class MaterialGenerateDto
{
    // What the material should be about, in the user's own words
    public string Request { get; set; } = string.Empty;
    // Answers to the questions the AI asked. With them, or with SkipQuestions, the answer is always a material
    public List<MaterialAnswerDto> Answers { get; set; } = [];
    public bool SkipQuestions { get; set; }
    // Made by the client once per "generate": a retried request gets the same material, not a second one
    public Guid RequestId { get; set; }
    // The interface language, for the questions' wording when the request doesn't show one
    public string? Locale { get; set; }
}

public class MaterialAnswerDto
{
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
}

// Either questions to answer first (nothing was made or counted) or the new material
public class MaterialGenerateResultDto
{
    public List<ClarifyingQuestionDto>? Questions { get; init; }
    public MaterialCreateResponseDto? Material { get; init; }
    public int NotesCreated { get; init; }
    public int QuestionsCreated { get; init; }
    public int WordsCreated { get; init; }
}

public class ClarifyingQuestionDto
{
    public required string Text { get; init; }
    // Empty: only a free answer fits
    public List<string> Options { get; init; } = [];
}

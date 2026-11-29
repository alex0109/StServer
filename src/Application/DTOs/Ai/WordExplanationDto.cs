namespace Application.DTOs.Ai;

// How a dictionary word is used in everyday life. Shown once, never saved
public class WordExplanationDto
{
    public required string Term { get; init; }
    public required string Meaning { get; init; }
    public required List<WordUsageExampleDto> Examples { get; init; }
    public required List<string> Collocations { get; init; }
    public string? Tip { get; init; }
    // Every form of the word, grouped by tense or category; none when the model gave no usable table
    public WordFormsDto? Forms { get; init; }
}

public class WordFormsDto
{
    // How the word changes, in one sentence
    public required string Summary { get; init; }
    public required List<WordFormGroupDto> Groups { get; init; }
}

public class WordFormGroupDto
{
    public required string Title { get; init; }
    public required List<WordFormDto> Forms { get; init; }
    public string? Note { get; init; }
}

public class WordFormDto
{
    // In the explanation language: "я", "множина"
    public required string Label { get; init; }
    // In the word's own language
    public required string Form { get; init; }
}

public class WordUsageExampleDto
{
    // In the language of the word
    public required string Sentence { get; init; }
    public required string Translation { get; init; }
    // Where you would say it: "at a café", "at work"
    public required string Situation { get; init; }
}

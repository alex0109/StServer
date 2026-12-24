namespace Application.SentenceDrills;

// What AI said about one drill, as it is stored on the attempt (jsonb). Shared by the service that writes it and
// the repository that reads it back for recurring mistakes. Each correction keeps a stable id, so a card made
// from it is made only once
public sealed class SentenceDrillFeedback
{
    public List<SentenceDrillStoredCorrection> Corrections { get; set; } = [];
    public string Comment { get; set; } = "";
    public bool? WordUsed { get; set; }
    public bool? RightMeaning { get; set; }
    public string? Example { get; set; }
}

public sealed class SentenceDrillStoredCorrection
{
    public Guid Id { get; set; }
    public int Start { get; set; }
    public int End { get; set; }
    public string Original { get; set; } = "";
    public string Correction { get; set; } = "";
    public string Explanation { get; set; } = "";
    // The essay correction category and rule code as strings, the same spelling essays store
    public string Category { get; set; } = "";
    public string RuleCode { get; set; } = "";
    public string Severity { get; set; } = "";
    // The review-queue card made from this correction, once asked for
    public Guid? QuestionId { get; set; }
}

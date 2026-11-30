namespace Application.Essays;

// The essays section. Off: the API answers 404 and essays stay notes in materials, as before. The move of essay
// notes runs either way, so the section has everything once it is turned on. PreviewUserIds see it while it is off
public class EssaysOptions
{
    public const string SectionName = "Essays";

    public bool Enabled { get; set; }
    public List<Guid> PreviewUserIds { get; set; } = [];

    // Longest text of one draft, about 3000 words
    public int MaxChars { get; set; } = EssayRules.MaxEssayLength;

    // A rule broken in this many of the last WindowEssays essays of a language is a recurring mistake
    public int RecurringThreshold { get; set; } = 3;
    public int RecurringWindowEssays { get; set; } = 5;

    // Exam mode when the time is up: "Overtime" keeps saving and marks the review, "Lock" refuses changes
    public string ExamOnExpiry { get; set; } = "Overtime";
    // Saves this long after the end still count as on time (a slow connection)
    public int ExamGraceSeconds { get; set; } = 30;

    public bool LocksOnExpiry => string.Equals(ExamOnExpiry, "Lock", StringComparison.OrdinalIgnoreCase);

    public bool IsOnFor(Guid userId) => Enabled || PreviewUserIds.Contains(userId);
}

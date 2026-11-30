namespace Domain.Entities;

// One version of the essay's text. Editable until it is submitted for a review, then it never changes
public class EssayDraft
{
    public Guid Id { get; set; }
    public Guid EssayId { get; set; }
    public Essay Essay { get; set; } = null!;
    // 1 for the first draft, then 2, 3...
    public int VersionNumber { get; set; }
    // Plain text, paragraphs separated by line breaks
    public required string Text { get; set; }
    public int WordCount { get; set; }
    // SHA-256 of the normalised text, set on submit: an unchanged text is not reviewed (or paid for) twice
    public string? TextHash { get; set; }
    // Raised on every save; a save with an older version is refused, so two tabs never overwrite each other
    public int Version { get; set; } = 1;
    public DateTime? SubmittedAt { get; set; }
    // Exam mode: when the timer started and when the time is up, kept by the server so refreshing or another tab
    // can't reset it
    public DateTime? ExamStartedAt { get; set; }
    public DateTime? ExamEndsAt { get; set; }
    // The challenge: dictionary words the learner set out to use, [{entryId, term, translation}]
    public System.Text.Json.JsonDocument? ChallengeWords { get; set; }
    public ICollection<EssayReview> Reviews { get; set; } = new List<EssayReview>();
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

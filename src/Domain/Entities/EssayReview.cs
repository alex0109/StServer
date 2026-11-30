using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Domain.Utility.Essay;

namespace Domain.Entities;

// The AI review of one submitted draft: scores, comments and corrections
public class EssayReview
{
    public Guid Id { get; set; }
    public Guid DraftId { get; set; }
    public EssayDraft Draft { get; set; } = null!;
    public Guid UserId { get; set; }
    public EssayReviewStatus Status { get; set; }
    public EssayRejectReason? RejectReason { get; set; }
    // The exam format it was reviewed for; null for the general review
    [MaxLength(32)]
    public string? Format { get; set; }
    [MaxLength(16)]
    public string? FeedbackLanguage { get; set; }
    // [{criterion, score, comment, band}]
    public JsonDocument? Criteria { get; set; }
    public int? OverallScore { get; set; }
    // The estimated result on the exam's own scale: an IELTS band like "6.5", or a level like "B1" or "below_A2"
    [MaxLength(16)]
    public string? ExamResult { get; set; }
    public JsonDocument? Strengths { get; set; }
    public JsonDocument? Improvements { get; set; }
    public bool IsTextTruncated { get; set; }
    [MaxLength(64)]
    public string? Provider { get; set; }
    [MaxLength(64)]
    public string? Model { get; set; }
    [MaxLength(32)]
    public string? PromptVersion { get; set; }
    [MaxLength(32)]
    public string? RubricVersion { get; set; }
    [MaxLength(32)]
    public string? TaxonomyVersion { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    // The AI usage reservation the review is paid with
    public Guid? AiUsageId { get; set; }
    // Copied from the essay note's last check
    public bool IsLegacy { get; set; }
    // The text was edited after this review was written, so its corrections may not match it any more
    public bool IsOutdated { get; set; }
    // Exam mode: the text was still being written after the time was up
    public bool WrittenOvertime { get; set; }
    // Challenge words the review found in the text, in any form: ["Termin", ...]
    public JsonDocument? UsedChallengeWords { get; set; }
    // Read aloud: the corrected text as audio, recorded once and kept in private storage
    public EssayAudioStatus? AudioStatus { get; set; }
    [MaxLength(300)]
    public string? AudioPath { get; set; }
    public Guid? AudioUsageId { get; set; }
    public ICollection<EssayCorrection> Corrections { get; set; } = new List<EssayCorrection>();
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

using Application.Essays;
using Domain.Utility.Essay;

namespace Application.DTOs.Essay;

public class EssayCreateDto
{
    public string? Title { get; set; }
    // Ignored when a topic or an exam format sets it
    public string? Language { get; set; }
    public string? Level { get; set; }
    public EssayTaskType? TaskType { get; set; }
    public string? Format { get; set; }
    // A library topic: its text, language, level, kind, format and targets are copied
    public Guid? PromptId { get; set; }
    // The task text when there is no library topic (own or AI-made)
    public string? Task { get; set; }
    public int? MinWords { get; set; }
    public int? MaxWords { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public Guid? MaterialId { get; set; }
}

// Null fields are not changed; an empty string clears task, format or level
public class EssayUpdateDto
{
    public string? Title { get; set; }
    public string? Language { get; set; }
    public string? Level { get; set; }
    public EssayTaskType? TaskType { get; set; }
    public string? Format { get; set; }
    public string? Task { get; set; }
}

public class EssayDraftSaveDto
{
    public string Text { get; set; } = "";
    // The version the client last saw; an older one means another tab saved in between
    public int Version { get; set; }
}

public class EssayListItemDto
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public string? Language { get; init; }
    public string? Level { get; init; }
    public required EssayTaskType TaskType { get; init; }
    public string? Format { get; init; }
    public required EssayStatus Status { get; init; }
    public Guid? MaterialId { get; init; }
    public string? MaterialTitle { get; init; }
    public required int WordCount { get; init; }
    public int? Score { get; init; }
    public string? ExamResult { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required DateTime UpdatedAt { get; init; }
}

public class EssayDto
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public string? Language { get; init; }
    public string? Level { get; init; }
    public required EssayTaskType TaskType { get; init; }
    public string? Format { get; init; }
    public string? Task { get; init; }
    public Guid? PromptId { get; init; }
    public int? MinWords { get; init; }
    public int? MaxWords { get; init; }
    public int? TimeLimitMinutes { get; init; }
    public Guid? MaterialId { get; init; }
    public string? MaterialTitle { get; init; }
    public required EssayStatus Status { get; init; }
    // The draft being written or, when all are submitted, the latest one
    public required EssayDraftDto Draft { get; init; }
    public required List<EssayDraftSummaryDto> Drafts { get; init; }
    // The latest review of the latest submitted draft
    public EssayReviewDto? Review { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required DateTime UpdatedAt { get; init; }
    // The server's clock, so an exam countdown doesn't depend on the device's
    public DateTime ServerTime { get; init; }
    // "Overtime" or "Lock"
    public string ExamOnExpiry { get; init; } = "Overtime";
    // The current draft can take the challenge: the material has at least 3 words
    public bool ChallengeAvailable { get; init; }
}

public class EssayDraftDto
{
    public required Guid Id { get; init; }
    public required int VersionNumber { get; init; }
    public required string Text { get; init; }
    public required int WordCount { get; init; }
    public required int Version { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public required DateTime UpdatedAt { get; init; }
    public DateTime? ExamStartedAt { get; init; }
    public DateTime? ExamEndsAt { get; init; }
    public List<ChallengeWordDto> ChallengeWords { get; init; } = [];
}

public record ChallengeWordDto(Guid EntryId, string Term, string Translation);

public class EssayDraftSummaryDto
{
    public required Guid Id { get; init; }
    public required int VersionNumber { get; init; }
    public required int WordCount { get; init; }
    public DateTime? SubmittedAt { get; init; }
    // The overall score of its completed review, if it has one
    public int? Score { get; init; }
}

// One draft with its completed review, for comparing drafts
public class EssayDraftWithReviewDto
{
    public required EssayDraftDto Draft { get; init; }
    public EssayReviewDto? Review { get; init; }
}

public class EssayDraftSavedDto
{
    public required int Version { get; init; }
    public required int WordCount { get; init; }
    public required DateTime UpdatedAt { get; init; }
}

// What the server has when a save came with an old version
public class EssayDraftConflictDto
{
    public required string Text { get; init; }
    public required int Version { get; init; }
    public required int WordCount { get; init; }
    public required DateTime UpdatedAt { get; init; }
}

public class EssayReviewDto
{
    public required Guid Id { get; init; }
    public required Guid DraftId { get; init; }
    public required EssayReviewStatus Status { get; init; }
    public EssayRejectReason? RejectReason { get; init; }
    public int? Score { get; init; }
    public required List<EssayCriterionDto> Criteria { get; init; }
    public required List<string> Strengths { get; init; }
    public required List<string> Improvements { get; init; }
    public required List<EssayCorrectionDto> Corrections { get; init; }
    public string? Format { get; init; }
    public string? ExamResult { get; init; }
    public string? FeedbackLanguage { get; init; }
    public required bool IsTextTruncated { get; init; }
    public required bool IsLegacy { get; init; }
    public required bool IsOutdated { get; init; }
    public bool WrittenOvertime { get; init; }
    public List<string> UsedChallengeWords { get; init; } = [];
    public required DateTime CreatedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
}

public class EssayCriterionDto
{
    public required EssayCriterion Criterion { get; init; }
    public required int Score { get; init; }
    public required string Comment { get; init; }
    // IELTS only: the band from 0 to 9
    public int? Band { get; init; }
}

public class EssayCorrectionDto
{
    public required Guid Id { get; init; }
    public int? Start { get; init; }
    public int? End { get; init; }
    public required string Original { get; init; }
    public required string Suggestion { get; init; }
    public required string Explanation { get; init; }
    public required EssayCorrectionCategory Category { get; init; }
    public string? RuleCode { get; init; }
    public required EssayCorrectionSeverity Severity { get; init; }
    // What the user already made from it
    public Guid? DictionaryEntryId { get; init; }
    public Guid? QuestionId { get; init; }
}

public class EssayPromptDto
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    public required string Language { get; init; }
    public string? Level { get; init; }
    public required EssayTaskType TaskType { get; init; }
    public string? Format { get; init; }
    public int? MinWords { get; init; }
    public int? MaxWords { get; init; }
    public int? TimeLimitMinutes { get; init; }
}

public class EssayPromptAdminDto
{
    public required Guid Id { get; init; }
    public string? SeedKey { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    public required string Language { get; init; }
    public string? Level { get; init; }
    public required EssayTaskType TaskType { get; init; }
    public string? Format { get; init; }
    public int? MinWords { get; init; }
    public int? MaxWords { get; init; }
    public int? TimeLimitMinutes { get; init; }
    public required bool IsActive { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required DateTime UpdatedAt { get; init; }
}

public class EssayPromptSaveDto
{
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Language { get; set; } = "";
    public string? Level { get; set; }
    public EssayTaskType TaskType { get; set; }
    public string? Format { get; set; }
    public int? MinWords { get; set; }
    public int? MaxWords { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public bool IsActive { get; set; } = true;
}

public class EssayTopicGenerateDto
{
    public string Language { get; set; } = "";
    public string? Level { get; set; }
    public EssayTaskType TaskType { get; set; }
    public string? Format { get; set; }
}

// An AI-made topic: nothing is stored, it becomes the task of the essay created from it
public class EssayTopicDto
{
    public required string Title { get; init; }
    public required string Task { get; init; }
    public required string Language { get; init; }
    public string? Level { get; init; }
    public required EssayTaskType TaskType { get; init; }
    public string? Format { get; init; }
    public int? MinWords { get; init; }
    public int? MaxWords { get; init; }
    public int? TimeLimitMinutes { get; init; }
}

public class EssayMigrationReportDto
{
    public required int NotesSeen { get; init; }
    public required int Migrated { get; init; }
    public required int Refreshed { get; init; }
    public required int AlreadyMigrated { get; init; }
    public required int Unreadable { get; init; }
    public required int WithReview { get; init; }
    public required int CorrectionsAnchored { get; init; }
    public required int CorrectionsUnanchored { get; init; }
}

// What deleting the moved essay notes did: deleted ones had a verified essay; the rest stay, by reason
public class EssayNoteCleanupReportDto
{
    public required int Checked { get; init; }
    public required int Deleted { get; init; }
    public required int Kept { get; init; }
    public required int KeptWithoutEssay { get; init; }
    public required int KeptChangedSinceMove { get; init; }
    public required int KeptNotMatching { get; init; }
    public required List<Guid> KeptNoteIds { get; init; }
}

public class EssayMigrationCheckDto
{
    public required int EssayNotes { get; init; }
    public required int WithEssay { get; init; }
    public required int Missing { get; init; }
    public required int TextMismatches { get; init; }
    public required int ReviewMismatches { get; init; }
    // Ids only, never text: what to look at when a number is not zero
    public required List<Guid> MissingNoteIds { get; init; }
    public required List<Guid> MismatchedNoteIds { get; init; }
}

using System.Text.Json;
using Domain.Utility.Activity;
using Domain.Utility.Share;
using Domain.Utility.Ai;
using Domain.Utility.Attempt;
using Domain.Utility.Dictionary;
using Domain.Utility.Essay;
using Domain.Utility.Flashcard;
using Domain.Utility.Library;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Domain.Utility.Notification;
using Domain.Utility.Question;
using Domain.Utility.Result;
using Domain.Utility.Review;
using Domain.Utility.Subscription;

namespace Application.DTOs.Account;

// Everything the app keeps about one user, as it is stored. Rich text and drawings stay the editor JSON
public record AccountExportDto
{
    public required DateTime ExportedAt { get; init; }
    public required Guid UserId { get; init; }
    public string? Email { get; init; }

    public required List<ExportMaterial> Materials { get; init; }
    public required List<ExportTag> Tags { get; init; }
    public required List<ExportNote> Notes { get; init; }
    public required List<ExportQuestion> Questions { get; init; }
    public required List<ExportAttempt> Attempts { get; init; }
    public required List<ExportDictionary> Dictionaries { get; init; }
    public required List<ExportFlashcardSession> FlashcardSessions { get; init; }
    public required List<ExportFlashcardReview> FlashcardReviews { get; init; }
    public required List<ExportQuestionReviewSession> QuestionReviewSessions { get; init; }
    public required List<ExportQuestionReview> QuestionReviews { get; init; }
    public required List<ExportShare> Shares { get; init; }
    public required List<ExportLibraryRequest> LibraryRequests { get; init; }
    public required List<ExportLibraryItem> LibraryItems { get; init; }
    public ExportProfile? Profile { get; init; }
    public ExportSettings? Settings { get; init; }
    public ExportTelegram? Telegram { get; init; }
    public ExportSubscription? Subscription { get; init; }
    public required List<ExportNotification> Notifications { get; init; }
    public required List<ExportAiUsage> AiUsage { get; init; }
    public required List<ExportAiUsageMonth> AiUsageMonths { get; init; }
    // History of the materials: what was done on them and when
    public List<ExportMaterialActivity> MaterialActivity { get; init; } = [];
    // Progress cards shared, with what each one shows, and the code of the user's "join" links
    public List<ExportShareCard> ShareCards { get; init; } = [];
    public string? ReferralCode { get; init; }
    // Essays with every draft and review
    public List<ExportEssay> Essays { get; init; } = [];
    // Groups the user is or was in; other members are not part of anyone else's export
    public List<ExportGroupMembership> Groups { get; init; } = [];
    // Phrases the user sent or got; who the other one is stays out
    public List<ExportNudge> Nudges { get; init; } = [];
    public ExportOnboarding? Onboarding { get; init; }
    // Sentences and definitions the user wrote, with what AI said
    public List<ExportWordCheck> WordChecks { get; init; } = [];
    // Language level tests and the level each language has now
    public List<ExportLevelTest> LevelTests { get; init; } = [];
    public List<ExportLanguageLevel> LanguageLevels { get; init; } = [];
    // Stuart keeps no chats; only his limits for the user and what tripped them
    public ExportStuartState? Stuart { get; init; }
    public List<ExportStuartEvent> StuartEvents { get; init; } = [];
}

public record ExportStuartState(
    DateTime? CooldownUntil, DateTime? BlockedUntil, DateTime? FlaggedAt,
    bool InitiativesOff, DateTime? LastInitiativeAt, DateTime? InitiativesPausedUntil);

public record ExportStuartEvent(DateTime CreatedAt, string Category, int Strikes, bool ClosedConversation);

public record ExportLevelTest(
    Guid Id,
    string Language,
    System.Text.Json.JsonDocument Answers,
    string? Level,
    string? CloserTo,
    System.Text.Json.JsonDocument? Breakdown,
    string? WritingLevel,
    System.Text.Json.JsonDocument? Writing,
    DateTime CreatedAt,
    DateTime? FinishedAt);

public record ExportLanguageLevel(string Language, string Level, string? CloserTo, string? WritingLevel, DateTime MeasuredAt);

public record ExportEssay(
    Guid Id,
    Guid? MaterialId,
    string Title,
    string? Language,
    string? Level,
    EssayTaskType TaskType,
    string? Format,
    string? Task,
    EssayStatus Status,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    List<ExportEssayDraft> Drafts);

public record ExportEssayDraft(
    Guid Id,
    int VersionNumber,
    string Text,
    int WordCount,
    DateTime? SubmittedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    List<ExportEssayReview> Reviews);

public record ExportEssayReview(
    Guid Id,
    EssayReviewStatus Status,
    int? OverallScore,
    string? ExamResult,
    JsonDocument? Criteria,
    JsonDocument? Strengths,
    JsonDocument? Improvements,
    List<ExportEssayCorrection> Corrections,
    DateTime CreatedAt);

public record ExportEssayCorrection(
    string OriginalText,
    string SuggestedText,
    EssayCorrectionCategory Category,
    string? RuleCode,
    string Explanation);

public record ExportShareCard(
    Guid Id,
    string Slug,
    ShareCardTemplate Template,
    JsonDocument Snapshot,
    DateTime CreatedAt,
    DateTime? RevokedAt);

public record ExportMaterialActivity(
    Guid MaterialId,
    MaterialActivityType Type,
    DateTime OccurredAt,
    JsonDocument? Payload,
    bool IsBackfilled);

public record ExportMaterial(
    Guid Id,
    string Title,
    MaterialType Type,
    MaterialStatus Status,
    string? Link,
    JsonDocument? Content,
    bool IsActive,
    List<Guid> TagIds,
    List<ExportFile> Files,
    Guid? ImportedFromMaterialId,
    Guid? ImportedFromLibraryItemId,
    DateOnly? Deadline,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt);

// File content lives outside the database; the export lists what was attached
public record ExportFile(Guid Id, string FileName, string ContentType, long FileSize, DateTime CreatedAt);

public record ExportTag(Guid Id, string Name, string Color);

public record ExportNote(
    Guid Id,
    Guid MaterialId,
    string Title,
    NoteType Type,
    JsonDocument? TextContent,
    JsonDocument? DrawingContent,
    string? EssayTask,
    string? EssayFormat,
    JsonDocument? EssayReview,
    int Order,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record ExportQuestion(
    Guid Id,
    Guid MaterialId,
    Guid? NoteId,
    Guid? DictionaryEntryId,
    string Title,
    string? Answer,
    QuestionType Type,
    QuestionDifficulty Difficulty,
    string? Explanation,
    bool IsActive,
    List<ExportOption> Options,
    ExportReviewState? Progress,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt);

public record ExportOption(Guid Id, string Name, int Position, bool IsCorrect);

// Spaced repetition state of a word or a question
public record ExportReviewState(
    FlashcardAlgorithm Algorithm,
    FlashcardState State,
    DateTime Due,
    double Stability,
    double Difficulty,
    int ScheduledDays,
    int Reps,
    int Lapses,
    DateTime? LastReviewAt);

public record ExportAttempt(
    Guid Id,
    Guid MaterialId,
    AttemptStatus Status,
    DateTime StartedAt,
    DateTime? FinishedAt,
    List<ExportResult> Results);

public record ExportResult(
    Guid Id,
    Guid QuestionId,
    string? UserAnswer,
    List<Guid> UserAnswerOptionIds,
    bool IsCorrect,
    double Score,
    ConfidenceLevel? Confidence,
    ReviewRating Rating,
    EvaluationMethod Method,
    string? AiExplanation,
    TimeSpan TimeSpent,
    DateTime? OverriddenAt,
    DateTime AnsweredAt);

public record ExportDictionary(
    Guid Id,
    Guid MaterialId,
    string Title,
    string? Description,
    List<ExportWord> Words,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? Language = null);

public record ExportWord(
    Guid Id,
    string Term,
    string Translation,
    string? Transcription,
    PartOfSpeech? PartOfSpeech,
    string? Article,
    string? GrammarInfo,
    string? Example,
    string? ExampleTranslation,
    string? Note,
    List<string> Synonyms,
    bool IsArchived,
    ExportReviewState? Progress,
    DateTime CreatedAt,
    List<string>? Alternatives = null);

public record ExportFlashcardSession(
    Guid Id,
    Guid? DictionaryId,
    FlashcardSessionScope Scope,
    FlashcardSessionMode Mode,
    int CardsTotal,
    DateTime StartedAt,
    DateTime? FinishedAt);

public record ExportFlashcardReview(
    Guid Id,
    Guid? SessionId,
    Guid WordId,
    ReviewRating Rating,
    int? DurationMs,
    DateTime ReviewedAt,
    Domain.Utility.Flashcard.FlashcardExercise Exercise = Domain.Utility.Flashcard.FlashcardExercise.Card,
    Domain.Utility.Flashcard.ExerciseVerdict? Verdict = null,
    bool Overridden = false);

public record ExportQuestionReviewSession(Guid Id, int QuestionsTotal, DateTime StartedAt, DateTime? FinishedAt);

public record ExportQuestionReview(
    Guid Id,
    Guid QuestionId,
    Guid? AttemptId,
    Guid? SessionId,
    ReviewRating Rating,
    DateTime ReviewedAt);

public record ExportShare(Guid Id, Guid MaterialId, int ImportsCount, DateTime CreatedAt, DateTime? RevokedAt);

public record ExportLibraryRequest(
    Guid Id,
    LibraryRequestType Type,
    LibraryRequestStatus Status,
    Guid? MaterialId,
    Guid? LibraryItemId,
    string Title,
    string AuthorNickname,
    string? Comment,
    LibraryRejectionReason? RejectionReason,
    string? ReviewComment,
    DateTime CreatedAt,
    DateTime? ReviewedAt);

public record ExportLibraryItem(
    Guid Id,
    string Title,
    string AuthorNickname,
    LibraryItemStatus Status,
    int Version,
    int ImportsCount,
    DateTime PublishedAt,
    DateTime? RemovedAt);

public record ExportSettings(
    string? Email,
    bool EmailDailyReminder,
    bool EmailWeeklyDigest,
    bool EmailStreakReminder,
    bool TelegramDailyReminder = false,
    bool TelegramWeeklyDigest = false,
    bool TelegramStreakReminder = false,
    bool TelegramGroups = false,
    bool AllowNudges = true);

// The connected Telegram chat: its id is the Telegram user's id
public record ExportTelegram(long ChatId, DateTime LinkedAt, DateTime? BlockedAt);

public record ExportSubscription(SubscriptionTier Tier, DateTime? CurrentPeriodEnd, DateTime CreatedAt);

public record ExportNotification(
    Guid Id,
    NotificationType Type,
    JsonDocument Data,
    DateTime CreatedAt,
    DateTime? ReadAt,
    DateTime? EmailSentAt,
    DateTime? TelegramSentAt = null);

public record ExportAiUsage(
    AiFeature Feature,
    AiUsageStatus Status,
    string? Provider,
    string? Model,
    long InputTokens,
    long OutputTokens,
    DateTime CreatedAt);

// Older requests are kept only as monthly totals
public record ExportAiUsageMonth(
    int Year,
    int Month,
    AiFeature Feature,
    string Provider,
    string Model,
    int Requests,
    int FailedRequests,
    long InputTokens,
    long OutputTokens);

public record ExportProfile(
    string? TimeZone,
    string InterfaceLanguage,
    string? ExplanationLanguage,
    string? NativeLanguage,
    string? StudyLanguage,
    string? Nickname,
    int? DailyGoal,
    double? DesiredRetention,
    int? NewCardsPerDay,
    int? MaxReviewsPerDay,
    int? DailyReminderHour,
    int? StreakReminderHour);

public record ExportGroupMembership(
    Guid GroupId,
    string GroupName,
    bool IsOwner,
    Guid? MaterialId,
    DateTime JoinedAt,
    DateTime? LeftAt,
    DateTime? RemovedAt);

public record ExportNudge(Guid GroupId, bool Sent, Domain.Utility.Group.NudgePhrase Phrase, DateOnly Date, DateTime CreatedAt);

public record ExportOnboarding(
    Domain.Utility.Onboarding.OnboardingSubject? Subject,
    string? TargetLanguage,
    string? NativeLanguage,
    Domain.Utility.Onboarding.OnboardingGoal? Goal,
    string? ExamFormat,
    DateOnly? ExamDate,
    string? Level,
    Guid? MaterialId,
    DateTime CreatedAt,
    DateTime? CompletedAt,
    DateTime? SkippedAt);

public record ExportWordCheck(
    Guid Id,
    Guid WordId,
    Domain.Utility.Flashcard.FlashcardExercise Exercise,
    Domain.Utility.WordExercise.AnswerLanguage Language,
    string Answer,
    Domain.Utility.WordExercise.WordCheckVerdict? Verdict,
    System.Text.Json.JsonDocument? Feedback,
    DateTime CreatedAt);

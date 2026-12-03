using System.Text.Json;
using Application.Review;
using Domain.Entities;
using Domain.Utility.Activity;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Domain.Utility.Review;

namespace Application.MaterialHistory;

// Payloads of the activity log, one record per kind. Enums are numbers and names are camelCase:
// the backfill builds the same JSON in SQL (MaterialActivityRepository), so both must stay in step.
// ContainerStartedAt is when the attempt or session the answer belongs to started, by the server's
// clock: it lets the first answer of a sitting count the time spent before it
public sealed record AnswerPayload(
    Guid ItemId,
    bool Correct,
    double Score,
    int Weight,
    ReviewRating Rating,
    DateTime? ContainerStartedAt);

// Card state right after the review, so the mastery of a past day can be told without replaying FSRS
public sealed record ReviewPayload(
    Guid ItemId,
    bool Correct,
    double? Score,
    ReviewRating Rating,
    FlashcardState? StateAfter,
    double? StabilityAfter,
    DateTime? ContainerStartedAt,
    // How the word was practised; "I was right" answers count for the learner, never for points or rankings
    FlashcardExercise? Exercise = null,
    bool Overridden = false);

public sealed record ItemPayload(Guid ItemId);

public sealed record NotePayload(Guid ItemId, NoteType NoteType);

public sealed record EssayPayload(Guid ItemId, int Score, int WordCount, int Errors, string? Format);

// From is null for completions rebuilt from the material's status, the change itself was never stored
public sealed record StatusPayload(MaterialStatus? From, MaterialStatus To);

// Builds every event of the log: the one place that knows its keys and payloads
public static class MaterialActivities
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Keys, shared with the backfill SQL
    public static string AnswerKey(Guid resultId) => $"res:{resultId}";
    public static string TodayQuestionKey(Guid sessionId, Guid questionId) => $"qrs:{sessionId}:{questionId}";
    public static string FlashcardKey(Guid reviewId) => $"fr:{reviewId}";
    public static string WordKey(Guid entryId) => $"entry:{entryId}";
    public static string NoteKey(Guid noteId) => $"note:{noteId}";
    // The check time exactly as stored in the note's review JSON, so the backfill reads the same text
    public static string EssayKey(Guid noteId, string checkedAt) => $"essay:{noteId}:{checkedAt}";
    public static string StatusKey(Guid materialId, int version) => $"status:{materialId}:{version}";

    public static MaterialActivityEvent Answered(Guid materialId, Attempt attempt, Result result) =>
        New(result.UserId, materialId, MaterialActivityType.QuestionAnswered, result.AnsweredAt, AnswerKey(result.Id),
            new AnswerPayload(result.QuestionId, result.IsCorrect, result.Score, result.Weight, result.Rating, attempt.StartedAt));

    public static MaterialActivityEvent TodayQuestion(
        Question question,
        QuestionReviewSession session,
        bool correct,
        double score,
        ReviewRating rating,
        IReviewCardState after,
        DateTime reviewedAt) =>
        New(question.UserId, question.MaterialId, MaterialActivityType.QuestionReviewed, reviewedAt,
            TodayQuestionKey(session.Id, question.Id),
            new ReviewPayload(question.Id, correct, score, rating, after.State, after.Stability, session.StartedAt));

    public static MaterialActivityEvent Flashcard(
        Guid materialId,
        FlashcardReview review,
        FlashcardSession session,
        IReviewCardState after) =>
        New(review.UserId, materialId, MaterialActivityType.FlashcardReviewed, review.ReviewedAt, FlashcardKey(review.Id),
            new ReviewPayload(review.EntryId, ReviewDaySummary.IsRemembered(review.Rating), null, review.Rating,
                after.State, after.Stability, session.StartedAt, review.Exercise, review.Overridden));

    public static MaterialActivityEvent WordAdded(Guid userId, Guid materialId, DictionaryEntry entry) =>
        New(userId, materialId, MaterialActivityType.WordAdded, entry.CreatedAt, WordKey(entry.Id), new ItemPayload(entry.Id));

    public static MaterialActivityEvent NoteCreated(Note note) =>
        New(note.UserId, note.MaterialId, MaterialActivityType.NoteCreated, note.CreatedAt, NoteKey(note.Id),
            new NotePayload(note.Id, note.Type));

    public static MaterialActivityEvent EssayChecked(Note note, string checkedAtText, DateTime checkedAt, int score,
        int wordCount, int errors, string? format) =>
        New(note.UserId, note.MaterialId, MaterialActivityType.EssayChecked, checkedAt, EssayKey(note.Id, checkedAtText),
            new EssayPayload(note.Id, score, wordCount, errors, format));

    // A review of the essays section. A moved essay keeps its note's id, so its milestones count it as the same essay
    public static MaterialActivityEvent EssayReviewed(Essay essay, Guid materialId, Guid reviewId, DateTime reviewedAt,
        int score, int wordCount, int errors, string? format) =>
        New(essay.UserId, materialId, MaterialActivityType.EssayChecked, reviewedAt, $"essay-review:{reviewId}",
            new EssayPayload(essay.LegacyNoteId ?? essay.Id, score, wordCount, errors, format));

    // Null when the change doesn't touch "finished": other status changes are not history
    public static MaterialActivityEvent? StatusChanged(Material material, MaterialStatus from, DateTime at)
    {
        if (from == material.Status) return null;

        var type = material.Status == MaterialStatus.finished ? MaterialActivityType.MaterialCompleted
            : from == MaterialStatus.finished ? MaterialActivityType.MaterialReopened
            : (MaterialActivityType?)null;

        return type is { } kind
            ? New(material.UserId, material.Id, kind, at, StatusKey(material.Id, material.Version),
                new StatusPayload(from, material.Status))
            : null;
    }

    public static T? Read<T>(MaterialActivityEvent activity) where T : class =>
        activity.Payload?.Deserialize<T>(Json);

    // What session detection and the daily stats need of an event
    public static ActivityPoint ToPoint(MaterialActivityEvent activity) => activity.Type switch
    {
        MaterialActivityType.QuestionAnswered when Read<AnswerPayload>(activity) is { } answer =>
            new ActivityPoint(activity.MaterialId, activity.Type, activity.OccurredAt, answer.ContainerStartedAt, answer.Correct,
                answer.ItemId),
        MaterialActivityType.QuestionReviewed or MaterialActivityType.FlashcardReviewed when Read<ReviewPayload>(activity) is { } review =>
            new ActivityPoint(activity.MaterialId, activity.Type, activity.OccurredAt, review.ContainerStartedAt, review.Correct,
                review.ItemId, review.Overridden),
        // Words, notes and essays all carry the id of what they are about
        MaterialActivityType.WordAdded or MaterialActivityType.NoteCreated or MaterialActivityType.EssayChecked
            when Read<ItemPayload>(activity) is { } item =>
            new ActivityPoint(activity.MaterialId, activity.Type, activity.OccurredAt, null, null, item.ItemId),
        _ => new ActivityPoint(activity.MaterialId, activity.Type, activity.OccurredAt, null, null),
    };

    private static MaterialActivityEvent New<T>(
        Guid userId, Guid materialId, MaterialActivityType type, DateTime occurredAt, string key, T payload) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        MaterialId = materialId,
        Type = type,
        OccurredAt = occurredAt,
        Payload = JsonSerializer.SerializeToDocument(payload, Json),
        DedupeKey = key,
        IsBackfilled = false,
        CreatedAt = DateTime.UtcNow,
    };
}

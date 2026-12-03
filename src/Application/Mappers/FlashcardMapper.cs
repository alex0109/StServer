using Application.DTOs.Flashcard;
using Application.Schedulers;
using Domain.Entities;
using Domain.Utility.Flashcard;
using Domain.Utility.Review;

namespace Application.Mappers;

public static class FlashcardMapper
{
    // Card helpers take the shared contracts, so words and questions are scheduled by the same code
    public static FlashcardCard ToCard(IReviewCardState? progress, DateTime now)
    {
        if (progress is null) return FlashcardCard.CreateNew(now);

        return new FlashcardCard
        {
            State = progress.State,
            Due = progress.Due,
            Stability = progress.Stability,
            Difficulty = progress.Difficulty,
            ScheduledDays = progress.ScheduledDays,
            LearningSteps = progress.LearningSteps,
            Reps = progress.Reps,
            Lapses = progress.Lapses,
            LastReviewAt = progress.LastReviewAt,
        };
    }

    public static FlashcardCard ToPrevCard(IReviewLogEntry review)
    {
        return new FlashcardCard
        {
            State = review.PrevState,
            Due = review.PrevDue,
            Stability = review.PrevStability,
            Difficulty = review.PrevDifficulty,
            ScheduledDays = review.PrevScheduledDays,
            LearningSteps = review.PrevLearningSteps,
            Reps = review.PrevReps,
            Lapses = review.PrevLapses,
            LastReviewAt = review.PrevLastReviewAt,
        };
    }

    public static DictionaryEntryProgress ToProgressEntity(Guid entryId, Guid userId, FlashcardCard card, DateTime now)
    {
        var progress = new DictionaryEntryProgress
        {
            EntryId = entryId,
            UserId = userId,
            CreatedAt = now,
        };

        ApplyCard(progress, card, now);

        return progress;
    }

    public static void ApplyCard(IReviewCardState progress, FlashcardCard card, DateTime now)
    {
        progress.State = card.State;
        progress.Due = card.Due;
        progress.Stability = card.Stability;
        progress.Difficulty = card.Difficulty;
        progress.ScheduledDays = card.ScheduledDays;
        progress.LearningSteps = card.LearningSteps;
        progress.Reps = card.Reps;
        progress.Lapses = card.Lapses;
        progress.LastReviewAt = card.LastReviewAt;
        progress.UpdatedAt = now;
    }

    public static FlashcardProgressResponseDto ToProgressDto(DictionaryEntryProgress progress)
    {
        return new FlashcardProgressResponseDto
        {
            State = progress.State,
            Due = progress.Due,
            Stability = progress.Stability,
            Difficulty = progress.Difficulty,
            ScheduledDays = progress.ScheduledDays,
            LearningSteps = progress.LearningSteps,
            Reps = progress.Reps,
            Lapses = progress.Lapses,
            LastReviewAt = progress.LastReviewAt,
        };
    }

    public static FlashcardReview ToReviewEntity(
        Guid id,
        Guid userId,
        Guid? sessionId,
        Guid entryId,
        ReviewRating rating,
        int? durationMs,
        FlashcardCard before,
        DateTime now)
    {
        return new FlashcardReview
        {
            Id = id,
            UserId = userId,
            SessionId = sessionId,
            EntryId = entryId,
            Rating = rating,
            ReviewedAt = now,
            DurationMs = durationMs,
            ElapsedDays = before.LastReviewAt is DateTime lastReviewAt
                ? Math.Max(0, (now - lastReviewAt).TotalDays)
                : 0,
            PrevState = before.State,
            PrevDue = before.Due,
            PrevStability = before.Stability,
            PrevDifficulty = before.Difficulty,
            PrevScheduledDays = before.ScheduledDays,
            PrevLearningSteps = before.LearningSteps,
            PrevReps = before.Reps,
            PrevLapses = before.Lapses,
            PrevLastReviewAt = before.LastReviewAt,
        };
    }

    public static void ApplyPrevCard(IReviewLogEntry review, FlashcardCard before)
    {
        review.ElapsedDays = before.LastReviewAt is DateTime lastReviewAt
            ? Math.Max(0, (review.ReviewedAt - lastReviewAt).TotalDays)
            : 0;
        review.PrevState = before.State;
        review.PrevDue = before.Due;
        review.PrevStability = before.Stability;
        review.PrevDifficulty = before.Difficulty;
        review.PrevScheduledDays = before.ScheduledDays;
        review.PrevLearningSteps = before.LearningSteps;
        review.PrevReps = before.Reps;
        review.PrevLapses = before.Lapses;
        review.PrevLastReviewAt = before.LastReviewAt;
    }

    public static FlashcardReviewResponseDto ToReviewDto(FlashcardReview review, DictionaryEntryProgress? progress)
    {
        return new FlashcardReviewResponseDto
        {
            Id = review.Id,
            SessionId = review.SessionId,
            EntryId = review.EntryId,
            Rating = review.Rating,
            Exercise = review.Exercise,
            Verdict = review.Verdict,
            Overridden = review.Overridden,
            ReviewedAt = review.ReviewedAt,
            Progress = progress is null ? null : ToProgressDto(progress),
        };
    }

    public static FlashcardSession ToSessionEntity(
        Guid? dictionaryId,
        Guid userId,
        FlashcardSessionMode mode,
        int cardsTotal,
        DateTime now,
        FlashcardSessionScope scope = FlashcardSessionScope.Dictionary,
        SessionExercise exercise = SessionExercise.Cards)
    {
        return new FlashcardSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DictionaryId = dictionaryId,
            Scope = scope,
            Mode = mode,
            Exercise = exercise,
            CardsTotal = cardsTotal,
            StartedAt = now,
        };
    }

    public static FlashcardSessionResponseDto ToSessionDto(
        FlashcardSession session, IEnumerable<DictionaryEntry> cards, bool aiAvailable = false,
        Domain.Utility.WordExercise.AnswerLanguage definitionLanguage = Domain.Utility.WordExercise.AnswerLanguage.Native,
        string? level = null)
    {
        var list = cards.ToList();
        return new FlashcardSessionResponseDto
        {
            Exercise = session.Exercise,
            Exercises = list
                .Select((x, index) => (x.Id, Exercise: ExerciseChooser.For(session.Exercise, x.Progress?.State, x.Progress?.Stability, aiAvailable, index)))
                .ToDictionary(x => x.Id, x => x.Exercise),
            AiAvailable = aiAvailable,
            DefinitionLanguage = definitionLanguage,
            Level = level,
            Id = session.Id,
            DictionaryId = session.DictionaryId,
            Scope = session.Scope,
            Mode = session.Mode,
            CardsTotal = session.CardsTotal,
            Cards = list.Select(DictionaryMapper.ToEntryDto).ToList(),
            StartedAt = session.StartedAt,
            FinishedAt = session.FinishedAt,
        };
    }

    public static FlashcardSessionSummaryDto ToSummaryDto(FlashcardSession session)
    {
        return new FlashcardSessionSummaryDto
        {
            Id = session.Id,
            DictionaryId = session.DictionaryId,
            Scope = session.Scope,
            Mode = session.Mode,
            CardsTotal = session.CardsTotal,
            Reviewed = session.Reviews.Count,
            Again = session.Reviews.Count(r => r.Rating == ReviewRating.Again),
            Hard = session.Reviews.Count(r => r.Rating == ReviewRating.Hard),
            Good = session.Reviews.Count(r => r.Rating == ReviewRating.Good),
            Easy = session.Reviews.Count(r => r.Rating == ReviewRating.Easy),
            StartedAt = session.StartedAt,
            FinishedAt = session.FinishedAt,
        };
    }
}

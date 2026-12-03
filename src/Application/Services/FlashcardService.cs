using Application.Languages;
using Application.Evaluators;
using Application.MaterialHistory;
using Application.Constants;
using Application.DTOs.Flashcard;
using Application.Exceptions;
using Application.Interfaces;
using Application.Profile;
using Application.Schedulers;
using Application.Statistics;
using Application.Mappers;
using Domain.Entities;
using Domain.Utility.Flashcard;
using Domain.Utility.Review;
using Application.Observability;

namespace Application.Services;

public class FlashcardService : IFlashcardService
{
    private readonly IFlashcardRepository _flashcardRepository;
    private readonly IFlashcardSchedulerProvider _schedulers;
    private readonly IFlashcardProgressRebuilder _progressRebuilder;
    private readonly IUserContext _user;
    private readonly ILearningSettingsProvider? _learning;
    private readonly IUserTimeZoneProvider? _timeZones;
    private readonly IMaterialActivityRecorder? _activity;
    private readonly IUserProfileRepository? _profiles;
    private readonly WordTypingOptions _typing;
    private readonly IAiUsageService? _aiUsage;
    private readonly IOnboardingRepository? _onboarding;

    // A typed word or phrase; anything longer isn't a word
    private const int MaxTypedLength = 200;

    public FlashcardService(
        IFlashcardRepository flashcardRepository,
        IFlashcardSchedulerProvider schedulers,
        IFlashcardProgressRebuilder progressRebuilder,
        IUserContext user,
        ILearningSettingsProvider? learning = null,
        IUserTimeZoneProvider? timeZones = null,
        IMaterialActivityRecorder? activity = null,
        IUserProfileRepository? profiles = null,
        WordTypingOptions? typing = null,
        IAiUsageService? aiUsage = null,
        IOnboardingRepository? onboarding = null)
    {
        _aiUsage = aiUsage;
        _onboarding = onboarding;
        _profiles = profiles;
        _typing = typing ?? new WordTypingOptions();
        _flashcardRepository = flashcardRepository;
        _schedulers = schedulers;
        _progressRebuilder = progressRebuilder;
        _user = user;
        _learning = learning;
        _timeZones = timeZones;
        _activity = activity;
    }

    public async Task<FlashcardStatsResponseDto?> GetStatsAsync(Guid dictionaryId)
    {
        var userId = _user.UserId;

        if (!await _flashcardRepository.DictionaryExistsAsync(dictionaryId, userId)) return null;

        var entries = await _flashcardRepository.GetActiveEntriesWithProgressAsync(dictionaryId, userId);
        var now = DateTime.UtcNow;

        return new FlashcardStatsResponseDto
        {
            Total = entries.Count,
            New = entries.Count(IsNew),
            Learning = entries.Count(e => e.Progress?.State == FlashcardState.Learning),
            Review = entries.Count(e => e.Progress?.State == FlashcardState.Review),
            Relearning = entries.Count(e => e.Progress?.State == FlashcardState.Relearning),
            Due = entries.Count(e => IsDue(e, now)),
        };
    }

    public async Task<FlashcardSessionResponseDto?> StartSessionAsync(Guid dictionaryId, FlashcardSessionCreateDto dto)
    {
        var userId = _user.UserId;

        if (!await _flashcardRepository.DictionaryExistsAsync(dictionaryId, userId)) return null;

        var entries = await _flashcardRepository.GetActiveEntriesWithProgressAsync(dictionaryId, userId);
        var now = DateTime.UtcNow;

        // Daily limits hold for "due" sessions; "all" and picked words are practice the user asked for
        var budget = dto.Mode == FlashcardSessionMode.Due ? await BudgetAsync(userId, now) : DailyBudget.Unlimited;
        if (budget.ReviewsLeft == 0)
            throw new ConflictException("The daily review limit is reached");

        var cards = SelectCards(entries, dto, now, budget);
        if (cards.Count == 0)
            throw new ConflictException("There are no cards to review");

        EnsureKnownExercise(dto.Exercise);
        var session = FlashcardMapper.ToSessionEntity(dictionaryId, userId, dto.Mode, cards.Count, now, exercise: dto.Exercise);

        await _flashcardRepository.AddSessionAsync(session);
        await _flashcardRepository.SaveChangesAsync();

        var (ai, language, level) = await AiSettingsAsync(dto.Exercise, dictionaryId);
        return FlashcardMapper.ToSessionDto(session, cards, ai, language, level);
    }

    public async Task<FlashcardSessionResponseDto> StartTodaySessionAsync(
        FlashcardSessionCreateDto dto, DateTime dueByUtc, DateTime notReviewedSinceUtc, int maxCards)
    {
        var userId = _user.UserId;
        var limit = Math.Clamp(dto.Limit ?? maxCards, 1, FlashcardLimits.MaxSessionSize);

        List<DictionaryEntry> cards;
        if (dto.Mode == FlashcardSessionMode.Custom)
        {
            if (dto.EntryIds is null || dto.EntryIds.Count == 0)
                throw new BadRequestException("EntryIds are required for Custom mode");

            // Every id goes into one database query
            if (dto.EntryIds.Count > FlashcardLimits.MaxCustomEntryIds)
                throw new BadRequestException($"A custom session takes at most {FlashcardLimits.MaxCustomEntryIds} words");

            cards = (await _flashcardRepository.GetEntriesWithProgressAsync(userId, dto.EntryIds)).Take(limit).ToList();
        }
        else
        {
            // Only words studied before, most overdue first. New ones are met in their dictionary,
            // and a word answered today comes back tomorrow at the earliest
            cards = await _flashcardRepository.GetDueEntriesAsync(userId, dueByUtc, notReviewedSinceUtc, limit);
        }

        if (cards.Count == 0)
            throw new ConflictException("There are no cards to review");

        var now = DateTime.UtcNow;
        var mode = dto.Mode == FlashcardSessionMode.Custom ? FlashcardSessionMode.Custom : FlashcardSessionMode.Due;
        EnsureKnownExercise(dto.Exercise);
        var session = FlashcardMapper.ToSessionEntity(null, userId, mode, cards.Count, now, FlashcardSessionScope.Today, dto.Exercise);

        await _flashcardRepository.AddSessionAsync(session);
        await _flashcardRepository.SaveChangesAsync();

        var (ai, language, level) = await AiSettingsAsync(dto.Exercise, null);
        return FlashcardMapper.ToSessionDto(session, Shuffle(cards), ai, language, level);
    }

    public async Task<FlashcardSessionSummaryDto?> GetSessionAsync(Guid sessionId)
    {
        var session = await _flashcardRepository.GetSessionAsync(sessionId, _user.UserId);

        return session is null ? null : FlashcardMapper.ToSummaryDto(session);
    }

    public async Task<FlashcardSessionSummaryDto?> FinishSessionAsync(Guid sessionId)
    {
        var session = await _flashcardRepository.GetSessionAsync(sessionId, _user.UserId);
        if (session is null) return null;

        if (session.FinishedAt is null)
        {
            session.FinishedAt = DateTime.UtcNow;
            await _flashcardRepository.SaveChangesAsync();
        }

        return FlashcardMapper.ToSummaryDto(session);
    }

    public async Task<FlashcardReviewResponseDto?> AddReviewAsync(Guid sessionId, FlashcardReviewCreateDto dto)
    {
        var userId = _user.UserId;

        if (dto.Id == Guid.Empty)
            throw new BadRequestException("Review id is required");

        if (dto.Rating == ReviewRating.Manual)
            throw new BadRequestException("Manual rating can't be used in a session");

        var session = await _flashcardRepository.GetSessionAsync(sessionId, userId);
        if (session is null) return null;

        // Retried request: the review is already saved, return it as is
        var existing = await _flashcardRepository.GetReviewAsync(dto.Id, userId);
        if (existing is not null)
        {
            if (existing.SessionId != sessionId || existing.EntryId != dto.EntryId)
                throw new ConflictException("Review id is already used");

            var existingEntry = await _flashcardRepository.GetEntryWithProgressAsync(existing.EntryId, userId);

            return FlashcardMapper.ToReviewDto(existing, existingEntry?.Progress);
        }

        if (session.FinishedAt is not null)
            throw new ConflictException("Session is already finished");

        var entry = await _flashcardRepository.GetEntryWithProgressAsync(dto.EntryId, userId);
        // A "Today" session takes words from any of the user's dictionaries
        if (entry is null || (session.DictionaryId is Guid dictionaryId && entry.DictionaryId != dictionaryId)) return null;

        var (review, progress) = await RecordAsync(session, entry, dto.Id, dto.Rating, dto.DurationMs, FlashcardExercise.Card, null, false);
        return FlashcardMapper.ToReviewDto(review, progress);
    }

    // Whether AI exercises are offered, and where a definition starts: the learner's level from onboarding, else the
    // library material's, decides; up to A2 or without one in the learner's own language
    private async Task<(bool Ai, Domain.Utility.WordExercise.AnswerLanguage Language, string? Level)> AiSettingsAsync(
        SessionExercise exercise, Guid? dictionaryId)
    {
        if (exercise is not (SessionExercise.Mixed or SessionExercise.Ai) || _aiUsage is null)
            return (false, Domain.Utility.WordExercise.AnswerLanguage.Native, null);

        var userId = _user.UserId;
        var ai = await _aiUsage.CanUseAsync(userId, Domain.Utility.Ai.AiFeature.WordCheck);
        var level = (_onboarding is null ? null : (await _onboarding.GetAsync(userId))?.Level)
                    ?? (dictionaryId is { } id ? await _flashcardRepository.GetLibraryLevelAsync(id) : null);
        return (ai, DefinitionLanguageFor(level), level);
    }

    public static Domain.Utility.WordExercise.AnswerLanguage DefinitionLanguageFor(string? level) =>
        level is "B1" or "B2" or "C1" or "C2"
            ? Domain.Utility.WordExercise.AnswerLanguage.Target
            : Domain.Utility.WordExercise.AnswerLanguage.Native;

    // An AI-checked sentence or definition goes into the schedule like a typed word; the same review id twice is one review
    public async Task<FlashcardReviewResponseDto?> RecordCheckedAsync(
        Guid sessionId, Guid entryId, Guid reviewId, FlashcardExercise exercise, ExerciseVerdict verdict, int? durationMs)
    {
        var userId = _user.UserId;
        if (await _flashcardRepository.GetReviewAsync(reviewId, userId) is { } existing)
        {
            var existingEntry = await _flashcardRepository.GetEntryWithProgressAsync(existing.EntryId, userId);
            return FlashcardMapper.ToReviewDto(existing, existingEntry?.Progress);
        }

        var session = await _flashcardRepository.GetSessionAsync(sessionId, userId);
        var entry = await _flashcardRepository.GetEntryWithProgressAsync(entryId, userId);
        if (session is null || entry is null) return null;

        var (review, progress) = await RecordAsync(
            session, entry, reviewId, ExerciseVerdicts.Rating(verdict), durationMs, exercise, verdict, false);
        return FlashcardMapper.ToReviewDto(review, progress);
    }

    // One answer, whatever the exercise: the card's new schedule, the review and its place in the history
    private async Task<(FlashcardReview Review, DictionaryEntryProgress Progress)> RecordAsync(
        FlashcardSession session, DictionaryEntry entry, Guid reviewId, ReviewRating rating, int? durationMs,
        FlashcardExercise exercise, ExerciseVerdict? verdict, bool overridden)
    {
        var userId = _user.UserId;
        var sessionId = session.Id;
        var scheduler = _learning is null
            ? _schedulers.Current
            : UserFlashcardScheduler.For(_schedulers.Current, (await _learning.GetAsync(userId)).Overrides);

        // Card was scheduled by another algorithm and the background job has not reached it yet
        if (entry.Progress is not null && entry.Progress.Algorithm != scheduler.Algorithm)
        {
            await _progressRebuilder.RebuildEntryAsync(entry);
        }

        var now = DateTime.UtcNow;
        var before = FlashcardMapper.ToCard(entry.Progress, now);
        var after = scheduler.Schedule(before, rating, now);

        var progress = entry.Progress;
        if (progress is null)
        {
            progress = FlashcardMapper.ToProgressEntity(entry.Id, userId, after, now);
            await _flashcardRepository.AddProgressAsync(progress);
        }
        else
        {
            FlashcardMapper.ApplyCard(progress, after, now);
        }

        progress.Algorithm = scheduler.Algorithm;

        var review = FlashcardMapper.ToReviewEntity(
            reviewId, userId, sessionId, entry.Id, rating, durationMs, before, now);
        review.Exercise = exercise;
        review.Verdict = verdict;
        review.Overridden = overridden;

        await _flashcardRepository.AddReviewAsync(review);
        // The entry comes with its dictionary, which tells the material, also in a "Today" session
        if (entry.Dictionary is { } dictionary)
            _activity?.Record(MaterialActivities.Flashcard(dictionary.MaterialId, review, session, progress));
        await _flashcardRepository.SaveChangesAsync();
        AppMetrics.Review("word", session.Scope == FlashcardSessionScope.Today ? "today" : "dictionary");

        return (review, progress);
    }

    public async Task<bool> UndoReviewAsync(Guid sessionId, Guid reviewId)
    {
        var userId = _user.UserId;

        var review = await _flashcardRepository.GetReviewAsync(reviewId, userId);
        if (review is null || review.SessionId != sessionId) return false;

        var session = await _flashcardRepository.GetSessionAsync(sessionId, userId);
        if (session is null) return false;

        await UndoAsync(session, review);
        return true;
    }

    // The card goes back to how it was before the answer, and the answer leaves the history
    private async Task<DictionaryEntry?> UndoAsync(FlashcardSession session, FlashcardReview review)
    {
        var userId = _user.UserId;

        if (session.FinishedAt is not null)
            throw new ConflictException("Session is already finished");

        // Restoring an older snapshot would wipe out the reviews made after it
        if (await _flashcardRepository.HasLaterReviewAsync(review))
            throw new ConflictException("Only the latest review of a card can be undone");

        var entry = await _flashcardRepository.GetEntryWithProgressAsync(review.EntryId, userId);
        var hadProgress = review.PrevReps > 0 || review.PrevLastReviewAt is not null;
        var now = DateTime.UtcNow;

        if (entry?.Progress is not null)
        {
            if (hadProgress)
                FlashcardMapper.ApplyCard(entry.Progress, FlashcardMapper.ToPrevCard(review), now);
            else
                _flashcardRepository.RemoveProgress(entry.Progress);
        }

        _flashcardRepository.RemoveReview(review);
        // An undone answer did not happen, its history goes in the same save
        if (_activity is not null)
            await _activity.ForgetAsync(MaterialActivities.FlashcardKey(review.Id));
        await _flashcardRepository.SaveChangesAsync();

        return entry;
    }

    public async Task<FlashcardTypingResponseDto?> TypeAsync(Guid sessionId, FlashcardTypingDto dto)
    {
        var userId = _user.UserId;

        if (dto.ReviewId == Guid.Empty)
            throw new BadRequestException("Review id is required");
        if (dto.Answer?.Length > MaxTypedLength)
            throw new BadRequestException($"An answer is at most {MaxTypedLength} characters");

        var session = await _flashcardRepository.GetSessionAsync(sessionId, userId);
        if (session is null) return null;

        // Retried request: the first check stands
        if (await _flashcardRepository.GetReviewAsync(dto.ReviewId, userId) is { } existing)
        {
            if (existing.SessionId != sessionId || existing.EntryId != dto.EntryId || existing.Exercise != FlashcardExercise.Typing)
                throw new ConflictException("Review id is already used");

            var existingEntry = await _flashcardRepository.GetEntryWithProgressAsync(existing.EntryId, userId);
            var verdict = existing.Verdict ?? ExerciseVerdict.Wrong;
            return new FlashcardTypingResponseDto
            {
                Verdict = verdict,
                Reason = verdict == ExerciseVerdict.Correct ? TypingReason.Exact
                    : verdict == ExerciseVerdict.Almost ? TypingReason.Typo : TypingReason.Different,
                Expected = existingEntry is null ? "" : Expected(existingEntry, dto.Reversed).Answer,
                Review = FlashcardMapper.ToReviewDto(existing, existingEntry?.Progress),
            };
        }

        if (session.FinishedAt is not null)
            throw new ConflictException("Session is already finished");

        var entry = await _flashcardRepository.GetEntryWithProgressAsync(dto.EntryId, userId);
        if (entry is null || (session.DictionaryId is Guid dictionaryId && entry.DictionaryId != dictionaryId)) return null;

        // The words' language gives special letters and its rules; the translation is checked without them
        var language = entry.Dictionary?.Language ?? (_profiles is null ? null : (await _profiles.GetAsync(userId))?.StudyLanguage);
        var (answer, alternatives) = Expected(entry, dto.Reversed);
        var result = WordTypingEvaluator.Evaluate(
            answer, dto.Answer, alternatives, dto.Reversed ? null : LanguageRules.For(language), _typing);

        var rating = ExerciseVerdicts.Rating(result.Verdict);
        var (review, progress) = await RecordAsync(
            session, entry, dto.ReviewId, rating, dto.DurationMs, FlashcardExercise.Typing, result.Verdict, false);

        return new FlashcardTypingResponseDto
        {
            Verdict = result.Verdict,
            Reason = result.Reason,
            Expected = result.Expected,
            Highlight = result.Highlight,
            Hint = result.Hint,
            Review = FlashcardMapper.ToReviewDto(review, progress),
        };
    }

    // "I was right": a wrong typed answer is taken back and counted as known. It helps the learner's own schedule;
    // the flag keeps it out of every ranking and group's points
    public async Task<FlashcardReviewResponseDto?> OverrideAsync(Guid sessionId, Guid reviewId)
    {
        var userId = _user.UserId;
        var overrideId = OverrideIdOf(reviewId);

        // Retried request: already taken back
        if (await _flashcardRepository.GetReviewAsync(overrideId, userId) is { } done)
        {
            if (done.SessionId != sessionId) return null;
            var doneEntry = await _flashcardRepository.GetEntryWithProgressAsync(done.EntryId, userId);
            return FlashcardMapper.ToReviewDto(done, doneEntry?.Progress);
        }

        var review = await _flashcardRepository.GetReviewAsync(reviewId, userId);
        if (review is null || review.SessionId != sessionId) return null;

        if (review is not { Exercise: FlashcardExercise.Typing, Verdict: ExerciseVerdict.Wrong, Overridden: false })
            throw new ConflictException("Only a wrong typed answer can be taken back");

        var session = await _flashcardRepository.GetSessionAsync(sessionId, userId);
        if (session is null) return null;

        var durationMs = review.DurationMs;
        var entry = await UndoAsync(session, review);
        if (entry is null) return null;

        var (overridden, progress) = await RecordAsync(
            session, entry, overrideId, ReviewRating.Good, durationMs, FlashcardExercise.Typing, ExerciseVerdict.Wrong, true);
        return FlashcardMapper.ToReviewDto(overridden, progress);
    }

    // The word, with its article for a noun, or the translation; what else counts as right
    private static (string Answer, IReadOnlyCollection<string> Alternatives) Expected(DictionaryEntry entry, bool reversed)
    {
        if (reversed)
        {
            // "стіл, таблиця": each meaning on its own is right
            var meanings = entry.Translation.Split([',', ';', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return (entry.Translation, meanings.Length > 1 ? meanings : []);
        }

        var article = DictionaryMapper.ArticleOf(entry.PartOfSpeech, entry.Article);
        var word = article is not null && !entry.Term.StartsWith($"{article} ", StringComparison.OrdinalIgnoreCase)
            ? $"{article} {entry.Term}"
            : entry.Term;
        return (word, entry.Alternatives);
    }

    // The same id for every retry of one "I was right"
    private static Guid OverrideIdOf(Guid reviewId)
    {
        var bytes = System.Security.Cryptography.MD5.HashData([..reviewId.ToByteArray(), ..System.Text.Encoding.UTF8.GetBytes("override")]);
        return new Guid(bytes);
    }

    private static void EnsureKnownExercise(SessionExercise exercise)
    {
        if (!Enum.IsDefined(exercise)) throw new BadRequestException("Unknown exercise");
    }

    public async Task<bool> ResetProgressAsync(Guid entryId)
    {
        var userId = _user.UserId;

        var entry = await _flashcardRepository.GetEntryWithProgressAsync(entryId, userId);
        if (entry is null) return false;
        if (entry.Progress is null) return true;

        var now = DateTime.UtcNow;
        var before = FlashcardMapper.ToCard(entry.Progress, now);

        // Manual log keeps the review history consistent for FSRS
        var log = FlashcardMapper.ToReviewEntity(
            Guid.NewGuid(), userId, null, entry.Id, ReviewRating.Manual, null, before, now);

        await _flashcardRepository.AddReviewAsync(log);
        _flashcardRepository.RemoveProgress(entry.Progress);
        await _flashcardRepository.SaveChangesAsync();

        return true;
    }

    private async Task<DailyBudget> BudgetAsync(Guid userId, DateTime now)
    {
        if (_learning is null || _timeZones is null) return DailyBudget.Unlimited;

        var timeZone = await _timeZones.GetAsync(userId);
        var today = UserTimeZone.LocalDate(now, timeZone);

        return await _learning.GetBudgetAsync(
            userId, UserTimeZone.StartOfLocalDayUtc(today, timeZone), UserTimeZone.EndOfLocalDayUtc(today, timeZone));
    }

    private static List<DictionaryEntry> SelectCards(
        List<DictionaryEntry> entries,
        FlashcardSessionCreateDto dto,
        DateTime now,
        DailyBudget budget)
    {
        var defaultLimit = dto.Mode == FlashcardSessionMode.Due
            ? FlashcardLimits.DefaultSessionSize
            : FlashcardLimits.MaxSessionSize;
        var limit = Math.Clamp(dto.Limit ?? defaultLimit, 1, FlashcardLimits.MaxSessionSize);
        if (budget.ReviewsLeft is int reviewsLeft) limit = Math.Min(limit, reviewsLeft);

        var selected = dto.Mode switch
        {
            // Most overdue cards first, new cards fill the rest up to what the day still allows
            FlashcardSessionMode.Due => entries
                .Where(e => IsDue(e, now))
                .OrderBy(e => e.Progress!.Due)
                .Concat(entries.Where(IsNew).Take(budget.NewWordsLeft ?? int.MaxValue))
                .Take(limit)
                .ToArray(),
            FlashcardSessionMode.All => Shuffle(entries).Take(limit).ToArray(),
            FlashcardSessionMode.Custom => SelectCustom(entries, dto.EntryIds).Take(limit).ToArray(),
            _ => throw new BadRequestException("Unknown session mode"),
        };

        return Shuffle(selected);
    }

    private static IEnumerable<DictionaryEntry> SelectCustom(List<DictionaryEntry> entries, List<Guid>? entryIds)
    {
        if (entryIds is null || entryIds.Count == 0)
            throw new BadRequestException("EntryIds are required for Custom mode");

        var ids = entryIds.ToHashSet();

        return entries.Where(e => ids.Contains(e.Id));
    }

    private static List<DictionaryEntry> Shuffle(IEnumerable<DictionaryEntry> entries)
    {
        var result = entries.ToArray();
        Random.Shared.Shuffle(result);

        return result.ToList();
    }

    private static bool IsNew(DictionaryEntry entry) =>
        entry.Progress is null || entry.Progress.State == FlashcardState.New;

    private static bool IsDue(DictionaryEntry entry, DateTime now) =>
        !IsNew(entry) && entry.Progress!.Due <= now;
}

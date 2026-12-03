using System.Text.Json;
using Application.Ai;
using Application.Ai.Prompts;
using Application.DTOs.Question;
using Application.DTOs.WordExercise;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Languages;
using Application.Profile;
using Application.WordExercises;
using Domain.Entities;
using Domain.Utility.Flashcard;
using Domain.Utility.Question;
using Domain.Utility.WordExercise;
using Microsoft.Extensions.Logging;

namespace Application.Services;

// AI-checked sentences and definitions of dictionary words. One attempt id is checked and charged once; a check
// that fails or takes too long gives its units back and may be sent again. The learner's text is never logged
public class WordExerciseService : IWordExerciseService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IWordExerciseRepository _attempts;
    private readonly IFlashcardRepository _flashcards;
    private readonly IFlashcardService _schedule;
    private readonly IAiService _ai;
    private readonly IUserContext _user;
    private readonly WordExercisesOptions _options;
    private readonly IUserProfileRepository? _profiles;
    private readonly IOnboardingRepository? _onboarding;
    private readonly IQuestionService? _questions;
    private readonly ILogger<WordExerciseService>? _logger;
    private readonly TimeProvider _time;

    public WordExerciseService(
        IWordExerciseRepository attempts,
        IFlashcardRepository flashcards,
        IFlashcardService schedule,
        IAiService ai,
        IUserContext user,
        WordExercisesOptions? options = null,
        IUserProfileRepository? profiles = null,
        IOnboardingRepository? onboarding = null,
        IQuestionService? questions = null,
        ILogger<WordExerciseService>? logger = null,
        TimeProvider? time = null)
    {
        _attempts = attempts;
        _flashcards = flashcards;
        _schedule = schedule;
        _ai = ai;
        _user = user;
        _options = options ?? new WordExercisesOptions();
        _profiles = profiles;
        _onboarding = onboarding;
        _questions = questions;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    public async Task<WordCheckResponseDto?> CheckAsync(Guid sessionId, WordCheckRequestDto dto, CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId;
        if (dto.Id == Guid.Empty) throw new BadRequestException("Attempt id is required");
        if (!ExerciseChooser.IsAi(dto.Exercise)) throw new BadRequestException("Only a sentence or a definition is checked here");
        if (!Enum.IsDefined(dto.Language)) throw new BadRequestException("Unknown answer language");
        if (dto.Answer?.Length > _options.MaxChars) throw new BadRequestException($"An answer is at most {_options.MaxChars} characters");

        // Control characters and our data tags out; nothing left is no answer
        var answer = AiContentSanitizer.Clean(dto.Answer, _options.MaxChars);
        if (answer.Length == 0) throw new BadRequestException("Write an answer first");

        var session = await _flashcards.GetSessionAsync(sessionId, userId);
        if (session is null) return null;
        var entry = await _flashcards.GetEntryWithProgressAsync(dto.EntryId, userId);
        if (entry is null || (session.DictionaryId is Guid dictionaryId && entry.DictionaryId != dictionaryId)) return null;

        var attempt = await StartAsync(dto, sessionId, answer, userId);
        if (attempt.Status == WordCheckStatus.Done) return await RespondAsync(attempt, dto.DurationMs);

        var word = await WordAsync(entry, userId);
        IAiPrompt<WordCheckResult> prompt = attempt.Exercise == FlashcardExercise.Sentence
            ? new WordSentenceCheckPrompt(word, attempt.Answer)
            : new WordDefinitionCheckPrompt(word, attempt.Language, attempt.Answer);

        WordCheckResult result;
        try
        {
            var reservation = await _ai.ReserveAsync(prompt.Feature);
            attempt.AiUsageId = reservation.Id;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
            // The provider stops with the timeout, so a slow check costs nothing
            result = (await _ai.RunReservedAsync(prompt, reservation, new AiUnits<WordCheckResult>(1, StopsWithClient: true),
                _ => true, "AI could not check the answer", timeout.Token)).Value;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await FailAsync(attempt, "timeout");
            throw new AiUnavailableException("The check took too long. Nothing was charged, try again");
        }
        catch
        {
            await FailAsync(attempt, "failed");
            throw;
        }

        attempt.Verdict = result.Verdict;
        attempt.Feedback = JsonSerializer.SerializeToDocument(Feedback(attempt.Answer, result), Json);
        attempt.Status = WordCheckStatus.Done;
        attempt.CompletedAt = _time.GetUtcNow().UtcDateTime;
        await _attempts.SaveChangesAsync();

        _logger?.LogInformation(
            "Word check {AttemptId} for entry {EntryId}: {Exercise}, {Length} characters, verdict {Verdict}, {Corrections} corrections",
            attempt.Id, attempt.EntryId, attempt.Exercise, attempt.Answer.Length, result.Verdict, result.Corrections.Count);

        return await RespondAsync(attempt, dto.DurationMs);
    }

    public async Task<WordCheckCardDto?> MakeCardAsync(Guid attemptId, int index)
    {
        var userId = _user.UserId;
        var attempt = await _attempts.GetAsync(attemptId, userId);
        if (attempt is not { Status: WordCheckStatus.Done, Feedback: not null } || _questions is null) return null;

        var feedback = attempt.Feedback.Deserialize<StoredFeedback>(Json)!;
        var correction = feedback.Corrections.ElementAtOrDefault(index);
        if (correction is null) return null;

        var entry = await _flashcards.GetEntryWithProgressAsync(attempt.EntryId, userId);
        if (entry?.Dictionary is not { } dictionary) return null;
        if (correction.QuestionId is { } made)
            return new WordCheckCardDto { QuestionId = made, MaterialId = dictionary.MaterialId, Created = false };

        var site = _profiles is null ? null : (await _profiles.GetAsync(userId))?.InterfaceLanguage;
        var question = await _questions.CreateOpenQuestionAsync(dictionary.MaterialId, new OpenQuestionCreateDto
        {
            MaterialId = dictionary.MaterialId,
            Title = EssayLearningTexts.CardTitle(site, correction.Original),
            Answer = correction.Correction,
            Explanation = correction.Explanation,
            QuestionDifficulty = QuestionDifficulty.Medium,
        }) ?? throw new ConflictException("The material is gone");

        correction.QuestionId = question.Id;
        attempt.Feedback = JsonSerializer.SerializeToDocument(feedback, Json);
        await _attempts.SaveChangesAsync();

        return new WordCheckCardDto { QuestionId = question.Id, MaterialId = dictionary.MaterialId, Created = true };
    }

    // The attempt to check: a new one, or a failed one sent again. A second request while the first is checking waits
    private async Task<WordExerciseAttempt> StartAsync(WordCheckRequestDto dto, Guid sessionId, string answer, Guid userId)
    {
        for (var tries = 0; tries < 2; tries++)
        {
            if (await _attempts.GetAsync(dto.Id, userId) is { } existing)
            {
                if (existing.SessionId != sessionId || existing.EntryId != dto.EntryId || existing.Exercise != dto.Exercise)
                    throw new ConflictException("Attempt id is already used");
                if (existing.Status == WordCheckStatus.Pending)
                    throw new ConflictException("This answer is being checked already");
                if (existing.Status == WordCheckStatus.Done) return existing;

                // Failed before: checked again, with the answer sent now
                existing.Status = WordCheckStatus.Pending;
                existing.Answer = answer;
                existing.Language = dto.Language;
                await _attempts.SaveChangesAsync();
                return existing;
            }

            var attempt = new WordExerciseAttempt
            {
                Id = dto.Id,
                UserId = userId,
                EntryId = dto.EntryId,
                SessionId = sessionId,
                Exercise = dto.Exercise,
                Language = dto.Exercise == FlashcardExercise.Sentence ? AnswerLanguage.Target : dto.Language,
                Answer = answer,
                Status = WordCheckStatus.Pending,
                CreatedAt = _time.GetUtcNow().UtcDateTime,
            };
            if (await _attempts.TryAddAsync(attempt)) return attempt;
        }

        throw new ConflictException("This answer is being checked already");
    }

    private async Task FailAsync(WordExerciseAttempt attempt, string reason)
    {
        attempt.Status = WordCheckStatus.Failed;
        attempt.AiUsageId = null;
        await _attempts.SaveChangesAsync();
        _logger?.LogInformation("Word check {AttemptId} {Reason}: its units went back", attempt.Id, reason);
    }

    // The word's language: the dictionary's, else the one studied in the profile; explanations in the learner's own
    private async Task<WordCheckWord> WordAsync(DictionaryEntry entry, Guid userId)
    {
        var profile = _profiles is null ? null : await _profiles.GetAsync(userId);
        var code = entry.Dictionary?.Language ?? profile?.StudyLanguage;
        if (code == LanguageCodes.Other) code = null;
        var native = profile?.NativeLanguage is { } nativeCode && nativeCode != LanguageCodes.Other
            ? nativeCode
            : profile?.InterfaceLanguage;
        var level = (_onboarding is null ? null : (await _onboarding.GetAsync(userId))?.Level)
                    ?? (entry.DictionaryId is var dictionaryId ? await _flashcards.GetLibraryLevelAsync(dictionaryId) : null);

        return new WordCheckWord(
            entry.Term,
            entry.Article,
            entry.Translation,
            code,
            code is null ? null : LanguageCodes.PromptName(code),
            LanguageCodes.PromptName(native) ?? "Ukrainian",
            level);
    }

    // Marks are found in the answer by the server; one it can't find, or one overlapping a kept one, is dropped
    private static StoredFeedback Feedback(string answer, WordCheckResult result)
    {
        var anchors = CorrectionAnchoring.Locate(answer,
            result.Corrections.Select(x => new AnchorRequest(x.Original, x.ContextBefore, x.ContextAfter)).ToList());
        var kept = CorrectionAnchoring.KeepNonOverlapping(result.Corrections.Select((x, i) => (anchors[i], x.Severity)).ToList());

        var corrections = result.Corrections
            .Select((mark, i) => (mark, anchor: anchors[i], i))
            .Where(x => x.anchor is not null && kept.Contains(x.i))
            .OrderBy(x => x.anchor!.Value.Start)
            .Select(x => new StoredCorrection
            {
                Start = x.anchor!.Value.Start,
                End = x.anchor.Value.End,
                Original = answer[x.anchor.Value.Start..x.anchor.Value.End],
                Correction = x.mark.Correction,
                Explanation = x.mark.Explanation,
                Category = x.mark.Category.ToString(),
                RuleCode = x.mark.RuleCode,
                Severity = x.mark.Severity.ToString(),
            })
            .ToList();

        return new StoredFeedback
        {
            Corrections = corrections,
            Comment = result.Comment,
            WordUsed = result.WordUsed,
            RightMeaning = result.RightMeaning,
            Example = result.Example,
            Missing = result.Missing,
            ModelDefinition = result.ModelDefinition,
        };
    }

    // The verdict goes into the word's schedule as a typed word's would; an answer in the wrong language is not graded
    private async Task<WordCheckResponseDto> RespondAsync(WordExerciseAttempt attempt, int? durationMs)
    {
        var feedback = attempt.Feedback?.Deserialize<StoredFeedback>(Json) ?? new StoredFeedback();
        var verdict = attempt.Verdict ?? WordCheckVerdict.Incorrect;
        var review = verdict == WordCheckVerdict.WrongLanguage
            ? null
            : await _schedule.RecordCheckedAsync(attempt.SessionId, attempt.EntryId, attempt.Id, attempt.Exercise,
                verdict switch
                {
                    WordCheckVerdict.Correct => ExerciseVerdict.Correct,
                    WordCheckVerdict.Partly => ExerciseVerdict.Almost,
                    _ => ExerciseVerdict.Wrong,
                }, durationMs);

        return new WordCheckResponseDto
        {
            Id = attempt.Id,
            Exercise = attempt.Exercise,
            Language = attempt.Language,
            Answer = attempt.Answer,
            Verdict = verdict,
            Corrections = feedback.Corrections.Select((x, index) => new WordCheckCorrectionDto
            {
                Index = index,
                Start = x.Start,
                End = x.End,
                Original = x.Original,
                Correction = x.Correction,
                Explanation = x.Explanation,
                Category = x.Category,
                RuleCode = x.RuleCode,
                Severity = x.Severity,
                QuestionId = x.QuestionId,
            }).ToList(),
            Comment = feedback.Comment,
            WordUsed = feedback.WordUsed,
            RightMeaning = feedback.RightMeaning,
            Example = feedback.Example,
            Missing = feedback.Missing,
            ModelDefinition = feedback.ModelDefinition,
            Review = review,
        };
    }

    private sealed class StoredFeedback
    {
        public List<StoredCorrection> Corrections { get; set; } = [];
        public string Comment { get; set; } = "";
        public bool? WordUsed { get; set; }
        public bool? RightMeaning { get; set; }
        public string? Example { get; set; }
        public string? Missing { get; set; }
        public string? ModelDefinition { get; set; }
    }

    private sealed class StoredCorrection
    {
        public int Start { get; set; }
        public int End { get; set; }
        public string Original { get; set; } = "";
        public string Correction { get; set; } = "";
        public string Explanation { get; set; } = "";
        public string Category { get; set; } = "";
        public string RuleCode { get; set; } = "";
        public string Severity { get; set; } = "";
        public Guid? QuestionId { get; set; }
    }
}

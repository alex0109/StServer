using System.Text.Json;
using Application.Ai;
using Application.Ai.Prompts;
using Application.DTOs.Question;
using Application.DTOs.SentenceDrill;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Languages;
using Application.SentenceDrills;
using Domain.Entities;
using Domain.Utility.Question;
using Domain.Utility.SentenceDrill;
using Domain.Utility.WordExercise;
using Microsoft.Extensions.Logging;

namespace Application.Services;

public interface ISentenceDrillService
{
    Task<SentenceDrillResponseDto> CheckAsync(SentenceDrillCheckRequestDto dto, CancellationToken cancellationToken = default);

    Task<SentenceDrillCardDto?> MakeCardAsync(Guid attemptId, int index);
}

// AI-checked sentence drills, standalone. One attempt id is checked and charged once; a check that fails or takes
// too long gives its units back and may be sent again. There is no spaced-repetition schedule: a drill is practice,
// not review. The task comes back with the answer, so the trainer keeps no half-finished task. Learner text is never logged
public class SentenceDrillService : ISentenceDrillService
{
    private const int TimeoutSeconds = 15;
    private const int MaxChars = SentenceDrillAttempt.MaxAnswerLength;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ISentenceDrillRepository _attempts;
    private readonly IAiService _ai;
    private readonly IUserContext _user;
    private readonly ILanguageLevels _levels;
    private readonly IUserProfileRepository _profiles;
    private readonly IEssayLearningService _learning;
    private readonly IQuestionService _questions;
    private readonly ILogger<SentenceDrillService>? _logger;
    private readonly TimeProvider _time;

    public SentenceDrillService(
        ISentenceDrillRepository attempts,
        IAiService ai,
        IUserContext user,
        ILanguageLevels levels,
        IUserProfileRepository profiles,
        IEssayLearningService learning,
        IQuestionService questions,
        ILogger<SentenceDrillService>? logger = null,
        TimeProvider? time = null)
    {
        _attempts = attempts;
        _ai = ai;
        _user = user;
        _levels = levels;
        _profiles = profiles;
        _learning = learning;
        _questions = questions;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    public async Task<SentenceDrillResponseDto> CheckAsync(SentenceDrillCheckRequestDto dto, CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId;
        if (dto.Id == Guid.Empty) throw new BadRequestException("Attempt id is required");
        if (!Enum.IsDefined(dto.TaskType)) throw new BadRequestException("Unknown task");
        if (!EssayLanguages.IsKnown(dto.Language)) throw new BadRequestException("Unknown language");
        if (dto.Answer?.Length > MaxChars) throw new BadRequestException($"An answer is at most {MaxChars} characters");
        if (dto.TaskType == SentenceTaskType.Word && string.IsNullOrWhiteSpace(dto.Word))
            throw new BadRequestException("A word task needs a word");

        // Control characters and our data tags out; nothing left is no answer
        var answer = AiContentSanitizer.Clean(dto.Answer, MaxChars);
        if (answer.Length == 0) throw new BadRequestException("Write an answer first");

        var attempt = await StartAsync(dto, answer, userId);
        if (attempt.Status == WordCheckStatus.Done) return Respond(attempt);

        var prompt = new SentenceDrillPrompt(await TaskAsync(dto, userId), attempt.Answer);

        WordCheckResult result;
        try
        {
            var reservation = await _ai.ReserveAsync(prompt.Feature);
            attempt.AiUsageId = reservation.Id;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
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
            "Sentence drill {AttemptId}: {TaskType}, {Length} characters, verdict {Verdict}, {Corrections} corrections",
            attempt.Id, attempt.TaskType, attempt.Answer.Length, result.Verdict, result.Corrections.Count);

        return Respond(attempt);
    }

    public async Task<SentenceDrillCardDto?> MakeCardAsync(Guid attemptId, int index)
    {
        var userId = _user.UserId;
        var attempt = await _attempts.GetAsync(attemptId, userId);
        if (attempt is not { Status: WordCheckStatus.Done, Feedback: not null }) return null;

        var feedback = attempt.Feedback.Deserialize<SentenceDrillFeedback>(Json)!;
        var correction = feedback.Corrections.ElementAtOrDefault(index);
        if (correction is null) return null;

        // The card goes in the language's "From my essays" material, shared with the essays section
        var (materialId, _) = await _learning.ResolveLanguageMaterialAsync(attempt.Language);
        if (correction.QuestionId is { } made)
            return new SentenceDrillCardDto { QuestionId = made, MaterialId = materialId, Created = false };

        var site = (await _profiles.GetAsync(userId))?.InterfaceLanguage;
        var question = await _questions.CreateOpenQuestionAsync(materialId, new OpenQuestionCreateDto
        {
            MaterialId = materialId,
            Title = EssayLearningTexts.CardTitle(site, correction.Original),
            Answer = correction.Correction,
            Explanation = correction.Explanation,
            QuestionDifficulty = QuestionDifficulty.Medium,
        }) ?? throw new ConflictException("The material is gone");

        correction.QuestionId = question.Id;
        attempt.Feedback = JsonSerializer.SerializeToDocument(feedback, Json);
        await _attempts.SaveChangesAsync();

        return new SentenceDrillCardDto { QuestionId = question.Id, MaterialId = materialId, Created = true };
    }

    // A new attempt, or a failed one sent again. A second request while the first is checking waits
    private async Task<SentenceDrillAttempt> StartAsync(SentenceDrillCheckRequestDto dto, string answer, Guid userId)
    {
        for (var tries = 0; tries < 2; tries++)
        {
            if (await _attempts.GetAsync(dto.Id, userId) is { } existing)
            {
                if (existing.TaskType != dto.TaskType) throw new ConflictException("Attempt id is already used");
                if (existing.Status == WordCheckStatus.Pending) throw new ConflictException("This answer is being checked already");
                if (existing.Status == WordCheckStatus.Done) return existing;

                // Failed before: checked again, with the answer sent now
                existing.Status = WordCheckStatus.Pending;
                existing.Answer = answer;
                await _attempts.SaveChangesAsync();
                return existing;
            }

            var attempt = new SentenceDrillAttempt
            {
                Id = dto.Id,
                UserId = userId,
                TaskType = dto.TaskType,
                Language = dto.Language,
                Word = dto.TaskType == SentenceTaskType.Word ? Limit(dto.Word?.Trim(), 200) : null,
                Translation = dto.TaskType == SentenceTaskType.Word ? Limit(dto.Translation?.Trim(), 200) : null,
                RuleCode = dto.TaskType == SentenceTaskType.Rule ? RuleTaxonomy.Normalize(dto.Language, dto.RuleCode) : null,
                TaskText = Limit(dto.TaskText?.Trim(), 400),
                Answer = answer,
                Status = WordCheckStatus.Pending,
                CreatedAt = _time.GetUtcNow().UtcDateTime,
            };
            if (await _attempts.TryAddAsync(attempt)) return attempt;
        }

        throw new ConflictException("This answer is being checked already");
    }

    private async Task FailAsync(SentenceDrillAttempt attempt, string reason)
    {
        attempt.Status = WordCheckStatus.Failed;
        attempt.AiUsageId = null;
        await _attempts.SaveChangesAsync();
        _logger?.LogInformation("Sentence drill {AttemptId} {Reason}: its units went back", attempt.Id, reason);
    }

    // The task to check, built from the request (it carries the whole task) with the learner's level and language
    private async Task<SentenceDrillTask> TaskAsync(SentenceDrillCheckRequestDto dto, Guid userId)
    {
        var profile = await _profiles.GetAsync(userId);
        var native = profile?.NativeLanguage is { } nativeCode && nativeCode != LanguageCodes.Other
            ? nativeCode
            : profile?.InterfaceLanguage;
        var level = (await _levels.GetAsync(userId, dto.Language))?.Level;

        var rule = dto.TaskType == SentenceTaskType.Rule
            ? RuleTaxonomy.For(dto.Language).FirstOrDefault(x => x.Code == RuleTaxonomy.Normalize(dto.Language, dto.RuleCode))?.Description
              ?? "the grammar of the language"
            : null;
        var hint = dto.TaskType == SentenceTaskType.Situation
            ? SentenceSituations.ByKey(dto.SituationKey)?.Hint ?? "an everyday situation"
            : null;

        return new SentenceDrillTask(
            dto.TaskType,
            dto.Language,
            EssayLanguages.Name(dto.Language)!,
            LanguageCodes.PromptName(native) ?? "Ukrainian",
            level,
            Word: dto.Word?.Trim(),
            Translation: dto.Translation?.Trim(),
            RuleText: rule,
            SituationHint: hint);
    }

    // Marks are found in the answer by the server; one it can't find, or one overlapping a kept one, is dropped
    private static SentenceDrillFeedback Feedback(string answer, WordCheckResult result)
    {
        var anchors = CorrectionAnchoring.Locate(answer,
            result.Corrections.Select(x => new AnchorRequest(x.Original, x.ContextBefore, x.ContextAfter)).ToList());
        var kept = CorrectionAnchoring.KeepNonOverlapping(result.Corrections.Select((x, i) => (anchors[i], x.Severity)).ToList());

        var corrections = result.Corrections
            .Select((mark, i) => (mark, anchor: anchors[i], i))
            .Where(x => x.anchor is not null && kept.Contains(x.i))
            .OrderBy(x => x.anchor!.Value.Start)
            .Select(x => new SentenceDrillStoredCorrection
            {
                Id = Guid.NewGuid(),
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

        return new SentenceDrillFeedback
        {
            Corrections = corrections,
            Comment = result.Comment,
            WordUsed = result.WordUsed,
            RightMeaning = result.RightMeaning,
            Example = result.Example,
        };
    }

    private SentenceDrillResponseDto Respond(SentenceDrillAttempt attempt)
    {
        var feedback = attempt.Feedback?.Deserialize<SentenceDrillFeedback>(Json) ?? new SentenceDrillFeedback();
        return new SentenceDrillResponseDto
        {
            Id = attempt.Id,
            TaskType = attempt.TaskType,
            Language = attempt.Language,
            Answer = attempt.Answer,
            Verdict = attempt.Verdict ?? WordCheckVerdict.Incorrect,
            Corrections = feedback.Corrections.Select((x, index) => new SentenceDrillCorrectionDto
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
        };
    }

    private static string? Limit(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];
}

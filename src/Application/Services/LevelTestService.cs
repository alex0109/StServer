using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai.Prompts;
using Application.DTOs.LevelTest;
using Application.Exceptions;
using Application.Interfaces;
using Application.Languages;
using Application.Library;
using Application.LevelTest;
using Application.Onboarding;
using Application.Profile;
using Domain.Entities;
using Domain.Utility.Onboarding;

namespace Application.Services;

// The language level test: adaptive questions from the bank, the result on the account, an optional AI-checked text
public class LevelTestService : ILevelTestService
{
    private const int LibraryCandidates = 50;
    // Hard limits of the writing part; the task shows the range that fits the level
    public const int MinWritingWords = 20;
    public const int MaxWritingWords = 400;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly ILevelTestRepository _repo;
    private readonly LevelTestBanks _banks;
    private readonly IUserContext _user;
    private readonly IAiService _ai;
    private readonly IUserProfileService _profiles;
    private readonly TimeProvider _time;

    public LevelTestService(
        ILevelTestRepository repo,
        LevelTestBanks banks,
        IUserContext user,
        IAiService ai,
        IUserProfileService profiles,
        TimeProvider time)
    {
        _repo = repo;
        _banks = banks;
        _user = user;
        _ai = ai;
        _profiles = profiles;
        _time = time;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    // The results kept with a finished attempt
    private sealed record Breakdown(
        double Error, int Answered, int Correct, List<LevelTestSkillResult> Skills, List<string> WeakTopics, List<string> StrongTopics);

    public IReadOnlyList<LevelTestLanguageDto> GetLanguages() =>
        _banks.Languages
            .Select(code => new LevelTestLanguageDto { Language = code, Questions = _banks.Get(code)!.Items.Count })
            .ToList();

    public async Task<LevelTestStateDto> StartAsync(LevelTestStartDto dto)
    {
        var bank = _banks.Get(dto.Language) ?? throw new BadRequestException("There is no level test in this language");
        var userId = _user.CurrentUserId;
        var token = userId is null ? NewToken() : null;
        var seed = RandomNumberGenerator.GetInt32(int.MaxValue);
        var first = LevelTestEngine.Next(bank, [], seed)
                    ?? throw new InvalidOperationException($"Level test bank {bank.Language} has no questions");

        var attempt = new LevelTestAttempt
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = token is null ? null : Hash(token),
            Language = bank.Language,
            BankVersion = bank.Version,
            Seed = seed,
            CurrentItemId = first.Id,
            Answers = ToJson(new List<LevelTestAnswer>()),
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        await _repo.AddAsync(attempt);
        await _repo.SaveChangesAsync();

        return await StateAsync(attempt, token);
    }

    public async Task<LevelTestStateDto> GetAsync(Guid attemptId, string? token) =>
        await StateAsync(await LoadAsync(attemptId, token));

    public async Task<LevelTestStateDto> AnswerAsync(Guid attemptId, string? token, LevelTestAnswerDto dto)
    {
        var attempt = await LoadAsync(attemptId, token);
        var answers = ReadAnswers(attempt);

        // The same answer sent twice (a double tap, a retry after a lost response) changes nothing
        if (attempt.FinishedAt is not null || (dto.ItemId is not null && answers.Any(x => x.ItemId == dto.ItemId)))
            return await StateAsync(attempt);
        if (dto.ItemId != attempt.CurrentItemId)
            throw new ConflictException("Another question is on the screen");

        var bank = _banks.Get(attempt.Language) ?? throw new ConflictException("The test in this language is no longer available");
        // A question gone from a newer bank is skipped, not scored
        if (bank.Find(attempt.CurrentItemId) is { } item)
        {
            if (dto.Choice < LevelTestAnswerDto.DontKnow || dto.Choice >= item.Options.Count)
                throw new BadRequestException("No such option");
            var order = LevelTestEngine.OptionOrder(item, attempt.Seed);
            // "I don't know" is a wrong answer, without the lucky guess a random tap would be
            var correct = dto.Choice != LevelTestAnswerDto.DontKnow && order[dto.Choice] == item.Answer;
            answers.Add(new LevelTestAnswer(item.Id, item.Level, item.Skill, item.Topic, item.Options.Count, correct));
            attempt.Answers = ToJson(answers);
        }

        var next = LevelTestEngine.Next(bank, answers, attempt.Seed);
        attempt.CurrentItemId = next?.Id;
        attempt.UpdatedAt = Now;
        if (next is null) await FinishAsync(attempt, answers);

        await SaveAsync();
        return await StateAsync(attempt);
    }

    public async Task<LevelTestStateDto> ClaimAsync(Guid attemptId, string? token)
    {
        var userId = _user.UserId;
        var attempt = await _repo.GetAsync(attemptId) ?? throw new KeyNotFoundException("Level test not found");
        if (attempt.UserId == userId) return await StateAsync(attempt);
        if (attempt.UserId is not null || !TokenMatches(attempt, token)) throw new KeyNotFoundException("Level test not found");

        attempt.UserId = userId;
        // The account owns it now; the token no longer opens it
        attempt.TokenHash = null;
        attempt.ClaimedAt = Now;
        attempt.UpdatedAt = Now;
        if (attempt.FinishedAt is not null) await SaveLevelAsync(attempt);

        await SaveAsync();
        return await StateAsync(attempt);
    }

    public async Task<LevelWritingResultDto> SubmitWritingAsync(Guid attemptId, LevelWritingSubmitDto dto, CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId;
        var attempt = await _repo.GetAsync(attemptId);
        if (attempt is null || attempt.UserId != userId) throw new KeyNotFoundException("Level test not found");
        if (attempt.FinishedAt is null || attempt.Level is null) throw new ConflictException("Finish the test first");

        var text = dto.Text?.Trim() ?? "";
        var words = EssayWords(text);
        if (words < MinWritingWords) throw new BadRequestException($"Write at least {MinWritingWords} words");
        if (words > MaxWritingWords || text.Length > LevelWritingPrompt.MaxText)
            throw new BadRequestException($"Keep it under {MaxWritingWords} words");

        var bank = _banks.Get(attempt.Language) ?? throw new ConflictException("The test in this language is no longer available");
        var task = WritingTask(bank, attempt) ?? throw new ConflictException("This test has no writing task");
        var feedback = await _profiles.GetEssayFeedbackLanguageAsync(userId);
        var language = LanguageCodes.PromptName(attempt.Language) ?? attempt.Language;

        // A text in another language comes back to the quota, like an empty answer of any AI feature
        var answer = await _ai.RunAsync(new LevelWritingPrompt(text, task.Task, language, ProfileLanguages.PromptName(feedback)),
            draft => draft.InExpectedLanguage, $"The text is not written in {language}", cancellationToken);
        var draft = answer.Value;

        var result = new LevelWritingResultDto
        {
            Level = draft.Level,
            CloserTo = draft.CloserTo,
            Comment = draft.Comment,
            Strengths = draft.Strengths,
            Improvements = draft.Improvements,
            FeedbackLanguage = feedback,
            CheckedAt = Now,
        };
        attempt.Writing = JsonSerializer.SerializeToDocument(result, Json);
        attempt.WritingLevel = result.Level;
        attempt.UpdatedAt = Now;

        if (await _repo.GetLevelAsync(userId, attempt.Language) is { } level && level.AttemptId == attempt.Id)
            level.WritingLevel = result.Level;

        await SaveAsync();
        return result;
    }

    public async Task<IReadOnlyList<LanguageLevelDto>> GetMyLevelsAsync() =>
        LanguageLevelReader.ToDtos(await _repo.GetLevelsAsync(_user.UserId));

    public async Task<bool> DeleteMyLevelAsync(string language)
    {
        var row = await _repo.GetLevelAsync(_user.UserId, language);
        if (row is null) return false;
        _repo.RemoveLevel(row);
        await _repo.SaveChangesAsync();
        return true;
    }

    // A word count range for the task of each level, shown to the learner
    public static (int Min, int Max) WritingWords(string level) => level switch
    {
        "A1" => (25, 60),
        "A2" => (40, 90),
        "B1" => (80, 150),
        "B2" => (120, 200),
        "C1" => (150, 250),
        _ => (180, 300),
    };

    private async Task FinishAsync(LevelTestAttempt attempt, List<LevelTestAnswer> answers)
    {
        var outcome = LevelTestEngine.Result(answers);
        attempt.Level = outcome.Level;
        attempt.CloserTo = outcome.CloserTo;
        attempt.Ability = outcome.Ability;
        attempt.Breakdown = JsonSerializer.SerializeToDocument(new Breakdown(outcome.StandardError, outcome.Answered,
            outcome.Correct, outcome.Skills.ToList(), outcome.WeakTopics.ToList(), outcome.StrongTopics.ToList()), Json);
        attempt.FinishedAt = Now;
        if (attempt.UserId is not null) await SaveLevelAsync(attempt);
    }

    // The newest finished test is the level; claiming an older one later doesn't replace a newer result
    private async Task SaveLevelAsync(LevelTestAttempt attempt)
    {
        var userId = attempt.UserId!.Value;
        var measuredAt = attempt.FinishedAt!.Value;
        var row = await _repo.GetLevelAsync(userId, attempt.Language);
        if (row is null)
        {
            row = new LanguageLevel { UserId = userId, Language = attempt.Language, Level = attempt.Level! };
            await _repo.AddLevelAsync(row);
        }
        else if (row.MeasuredAt > measuredAt) return;

        row.Level = attempt.Level!;
        row.CloserTo = attempt.CloserTo;
        row.WritingLevel = attempt.WritingLevel;
        row.AttemptId = attempt.Id;
        row.MeasuredAt = measuredAt;
    }

    private async Task<LevelTestAttempt> LoadAsync(Guid attemptId, string? token)
    {
        var attempt = await _repo.GetAsync(attemptId);
        // Someone else's attempt looks the same as none
        var allowed = attempt is not null && (attempt.UserId is { } owner
            ? owner == _user.CurrentUserId
            : TokenMatches(attempt, token));
        return allowed ? attempt! : throw new KeyNotFoundException("Level test not found");
    }

    private async Task<LevelTestStateDto> StateAsync(LevelTestAttempt attempt, string? token = null)
    {
        var bank = _banks.Get(attempt.Language);
        var answered = ReadAnswers(attempt).Count;
        LevelTestQuestionDto? question = null;
        if (attempt.FinishedAt is null && bank?.Find(attempt.CurrentItemId) is { } item)
        {
            var order = LevelTestEngine.OptionOrder(item, attempt.Seed);
            question = new LevelTestQuestionDto
            {
                Id = item.Id,
                Skill = item.Skill,
                Text = item.Text,
                Stem = item.Stem,
                Options = order.Select(i => item.Options[i]).ToList(),
            };
        }

        return new LevelTestStateDto
        {
            AttemptId = attempt.Id,
            Language = attempt.Language,
            Token = token,
            Finished = attempt.FinishedAt is not null,
            Claimed = attempt.UserId is not null,
            Question = question,
            Answered = answered,
            MinQuestions = LevelTestEngine.MinItems,
            MaxQuestions = LevelTestEngine.MaxItems,
            Result = attempt.FinishedAt is null ? null : await ResultAsync(attempt, bank),
        };
    }

    private async Task<LevelTestResultDto> ResultAsync(LevelTestAttempt attempt, LevelTestBank? bank)
    {
        var breakdown = attempt.Breakdown?.Deserialize<Breakdown>(Json);
        var level = attempt.Level!;

        LevelTestTopicDto Topic(string key) => new()
        {
            Key = key,
            Names = bank?.Topic(key)?.Names ?? new Dictionary<string, string>(),
        };

        var candidates = await _repo.GetLibraryItemsAsync(attempt.Language, LibraryCandidates);
        var materials = OnboardingRecommender.Pick(new OnboardingProfile
            {
                Subject = OnboardingSubject.Language,
                TargetLanguage = attempt.Language,
                Level = level,
            }, candidates)
            .Select(x => LibraryRules.ToSummaryDto(x, _user.CurrentUserId, isImported: false))
            .ToList();

        var task = bank is null ? null : WritingTask(bank, attempt);
        var (min, max) = WritingWords(task?.Level ?? level);

        return new LevelTestResultDto
        {
            Level = level,
            CloserTo = attempt.CloserTo,
            Answered = breakdown?.Answered ?? 0,
            Correct = breakdown?.Correct ?? 0,
            FinishedAt = attempt.FinishedAt!.Value,
            Skills = (breakdown?.Skills ?? []).Select(x => new LevelTestSkillDto
            {
                Skill = x.Skill, Answered = x.Answered, Correct = x.Correct, Level = x.Level, Relation = x.Relation,
            }).ToList(),
            WeakTopics = (breakdown?.WeakTopics ?? []).Select(Topic).ToList(),
            StrongTopics = (breakdown?.StrongTopics ?? []).Select(Topic).ToList(),
            Materials = materials,
            WritingTask = task is null ? null : new LevelTestWritingTaskDto { Level = task.Level, Task = task.Task, MinWords = min, MaxWords = max },
            Writing = attempt.Writing?.Deserialize<LevelWritingResultDto>(Json),
        };
    }

    // A task of the result's level, or of the nearest level that has one; the same one for the same attempt
    private static LevelTestWritingTask? WritingTask(LevelTestBank bank, LevelTestAttempt attempt)
    {
        var wanted = LevelScale.Index(attempt.Level);
        var tasks = bank.Writing
            .GroupBy(x => x.Level)
            .OrderBy(g => Math.Abs(LevelScale.Index(g.Key) - wanted))
            .ThenBy(g => LevelScale.Index(g.Key))
            .FirstOrDefault()?
            .ToList();
        return tasks is null || tasks.Count == 0 ? null : tasks[(int)((uint)attempt.Seed % (uint)tasks.Count)];
    }

    private async Task SaveAsync()
    {
        try
        {
            await _repo.SaveChangesAsync();
        }
        catch (Exception exception) when (exception.GetType().Name == "DbUpdateConcurrencyException")
        {
            // Two answers to the same question at once: the first one counted
            throw new ConflictException("The test changed meanwhile");
        }
    }

    private static List<LevelTestAnswer> ReadAnswers(LevelTestAttempt attempt) =>
        attempt.Answers.Deserialize<List<LevelTestAnswer>>(Json) ?? [];

    private static JsonDocument ToJson(List<LevelTestAnswer> answers) => JsonSerializer.SerializeToDocument(answers, Json);

    private static int EssayWords(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static bool TokenMatches(LevelTestAttempt attempt, string? token) =>
        attempt.TokenHash is not null && !string.IsNullOrEmpty(token)
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(attempt.TokenHash));
}

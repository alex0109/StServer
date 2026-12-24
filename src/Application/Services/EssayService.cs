using Application.DTOs.Essay;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Mappers;
using Domain.Entities;
using Domain.Utility.Essay;

namespace Application.Services;

// Essays of the signed-in user: the list, writing with autosave, new drafts. Someone else's essay is "not found"
public class EssayService : IEssayService
{
    private readonly IEssayRepository _essays;
    private readonly IEssayPromptRepository _prompts;
    private readonly IUserContext _user;
    private readonly EssaysOptions _options;
    private readonly IContentLimits? _limits;
    private readonly IAiUsageService? _usage;
    private readonly IAudioStorage? _storage;
    private readonly TimeProvider _time;

    public EssayService(
        IEssayRepository essays,
        IEssayPromptRepository prompts,
        IUserContext user,
        EssaysOptions options,
        TimeProvider time,
        IContentLimits? limits = null,
        IAiUsageService? usage = null,
        IAudioStorage? storage = null)
    {
        _usage = usage;
        _storage = storage;
        _essays = essays;
        _prompts = prompts;
        _user = user;
        _options = options;
        _time = time;
        _limits = limits;
    }

    public Task<List<EssayListItemDto>> ListAsync(string? language, EssayStatus? status, EssayTaskType? taskType, Guid? materialId) =>
        _essays.ListAsync(_user.UserId, language, status, taskType, materialId);

    public async Task<EssayDto?> GetAsync(Guid essayId)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        if (essay is null) return null;

        return await ToDtoAsync(essay);
    }

    public async Task<EssayDto?> CreateAsync(EssayCreateDto dto)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var userId = _user.UserId;

        string? materialTitle = null;
        if (dto.MaterialId is { } materialId)
        {
            materialTitle = await _essays.GetMaterialTitleAsync(materialId, userId);
            if (materialTitle is null) return null;
        }

        var essay = new Essay
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            MaterialId = dto.MaterialId,
            Title = "",
            TaskType = EssayTaskType.Other,
            Status = EssayStatus.Draft,
            CreatedAt = now,
            UpdatedAt = now,
        };

        if (dto.PromptId is { } promptId)
        {
            // A library topic sets everything about the task; switched-off topics can't be picked any more
            var prompt = await _prompts.GetAsync(promptId);
            if (prompt is null || !prompt.IsActive) return null;

            essay.PromptId = prompt.Id;
            essay.Task = prompt.Text;
            essay.Language = prompt.Language;
            essay.Level = prompt.Level;
            essay.TaskType = prompt.TaskType;
            essay.Format = prompt.Format;
            essay.MinWords = prompt.MinWords;
            essay.MaxWords = prompt.MaxWords;
            essay.TimeLimitMinutes = prompt.TimeLimitMinutes;
            essay.Title = Title(dto.Title) ?? Shorten(prompt.Title, Essay.MaxTitleLength);
        }
        else
        {
            var format = ParseFormat(dto.Format);
            var level = format?.Level ?? ParseLevel(dto.Level);

            essay.Format = format?.Code;
            // An exam is written in its own language whatever was sent
            essay.Language = format?.Language ?? ParseLanguage(dto.Language)
                ?? throw new BadRequestException("Choose the language of the essay");
            essay.Level = level;
            essay.TaskType = dto.TaskType is { } taskType && Enum.IsDefined(taskType) ? taskType : DefaultTaskType(format);
            essay.Task = ParseTask(dto.Task);

            var facts = format?.Facts;
            var target = EssayRules.TargetWords(level);
            essay.MinWords = Positive(dto.MinWords) ?? facts?.MinWords ?? (format is null ? target?.Min : null);
            essay.MaxWords = Positive(dto.MaxWords) ?? (format is null ? target?.Max : null);
            essay.TimeLimitMinutes = Positive(dto.TimeLimitMinutes) ?? facts?.Minutes;
            essay.Title = Title(dto.Title)
                          ?? (essay.Task is { } task ? Shorten(FirstLine(task), Essay.MaxTitleLength) : null)
                          ?? throw new BadRequestException("Give the essay a title");
        }

        essay.Drafts.Add(new EssayDraft
        {
            Id = Guid.NewGuid(),
            EssayId = essay.Id,
            VersionNumber = 1,
            Text = "",
            WordCount = 0,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        });

        await _essays.AddAsync(essay);
        await _essays.SaveChangesAsync();

        return EssayMapper.ToDto(essay, null, materialTitle);
    }

    public async Task<EssayDto?> UpdateAsync(Guid essayId, EssayUpdateDto dto)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        if (essay is null) return null;

        if (dto.Title is not null)
            essay.Title = Title(dto.Title) ?? throw new BadRequestException("Give the essay a title");

        if (dto.Format is not null)
        {
            var format = dto.Format.Length == 0 ? null : ParseFormat(dto.Format);
            essay.Format = format?.Code;
            if (format is not null)
            {
                essay.Language = format.Language;
                essay.Level = format.Level;
                essay.MinWords = format.Facts.MinWords;
                essay.MaxWords = null;
                essay.TimeLimitMinutes = format.Facts.Minutes;
            }
        }

        // The language and level of an exam essay come from the exam
        if (dto.Language is not null && essay.Format is null)
            essay.Language = ParseLanguage(dto.Language) ?? throw new BadRequestException("Unknown essay language");

        if (dto.Level is not null && essay.Format is null)
            essay.Level = dto.Level.Length == 0 ? null : ParseLevel(dto.Level);

        if (dto.TaskType is { } taskType)
        {
            if (!Enum.IsDefined(taskType)) throw new BadRequestException("Unknown kind of essay");
            essay.TaskType = taskType;
        }

        if (dto.Task is not null)
        {
            essay.Task = ParseTask(dto.Task);
            // A task typed by hand is no longer the library topic
            essay.PromptId = null;
        }

        essay.UpdatedAt = _time.GetUtcNow().UtcDateTime;
        await _essays.SaveChangesAsync();

        return await ToDtoAsync(essay);
    }

    public async Task<bool> DeleteAsync(Guid essayId)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        if (essay is null) return false;

        // A review still running is paid by a reservation: it goes back with the essay
        if (_usage is not null)
            foreach (var usageId in await _essays.GetPendingUsageIdsAsync(essay.Id))
                await _usage.ReleaseAsync(usageId);

        // Recordings of it leave the storage, a recording still running gives its units back
        foreach (var (path, usageId, status) in await _essays.GetAudioAsync(essay.Id))
        {
            if (status == Domain.Utility.Essay.EssayAudioStatus.Generating && usageId is { } running && _usage is not null)
                await _usage.ReleaseAsync(running);
            if (path is not null && _storage is { IsConfigured: true }) await _storage.DeleteAsync(path);
        }

        _essays.Remove(essay);
        await _essays.SaveChangesAsync();

        // The essay note it was moved from goes too, or the nightly move would bring the essay back
        if (essay.LegacyNoteId is { } noteId) await _essays.DeleteEssayNotesAsync([noteId]);
        return true;
    }

    public async Task<EssayDraftSaveResult?> SaveDraftAsync(Guid essayId, Guid draftId, EssayDraftSaveDto dto)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        var draft = essay?.Drafts.FirstOrDefault(x => x.Id == draftId);
        if (essay is null || draft is null) return null;

        if (draft.SubmittedAt is not null)
            throw new ConflictException("This draft was sent for a review and can't be changed; write a new draft");

        // Exam mode with locking: after the time (and a short grace for the connection) nothing changes
        if (draft.ExamEndsAt is { } ends && _options.LocksOnExpiry
            && _time.GetUtcNow().UtcDateTime > ends.AddSeconds(_options.ExamGraceSeconds))
            throw new ExamTimeUpException();

        var text = EssayText.Normalize(dto.Text);
        if (text.Length > _options.MaxChars)
            throw new BadRequestException($"The essay is too long: at most {_options.MaxChars} characters");

        // Only what the text grows by counts against the storage limit
        if (_limits is not null && text.Length > draft.Text.Length)
            await _limits.EnsureStorageAsync(_user.UserId, text.Length - draft.Text.Length);

        var now = _time.GetUtcNow().UtcDateTime;
        var wordCount = EssayRules.CountWords(text);

        // Written only if nobody saved in between: two tabs never overwrite each other unnoticed
        if (!await _essays.TrySaveDraftAsync(draft.Id, dto.Version, text, wordCount, now))
        {
            var current = await _essays.GetDraftAsync(draft.Id);
            if (current is null) return null;
            if (current.SubmittedAt is not null)
                throw new ConflictException("This draft was sent for a review and can't be changed; write a new draft");

            return new EssayDraftSaveResult(null, new EssayDraftConflictDto
            {
                Text = current.Text,
                Version = current.Version,
                WordCount = current.WordCount,
                UpdatedAt = current.UpdatedAt,
            });
        }

        await _essays.TouchAsync(essay.Id, now);

        return new EssayDraftSaveResult(new EssayDraftSavedDto
        {
            Version = dto.Version + 1,
            WordCount = wordCount,
            UpdatedAt = now,
        }, null);
    }

    public async Task<EssayDto?> CreateDraftAsync(Guid essayId)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        if (essay is null) return null;

        var latest = essay.Drafts.OrderBy(x => x.VersionNumber).Last();
        if (latest.SubmittedAt is null)
            throw new ConflictException("The current draft is still being written");

        var now = _time.GetUtcNow().UtcDateTime;
        var draft = new EssayDraft
        {
            Id = Guid.NewGuid(),
            EssayId = essay.Id,
            VersionNumber = latest.VersionNumber + 1,
            Text = latest.Text,
            WordCount = latest.WordCount,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
        _essays.AddDraft(draft);
        essay.Drafts.Add(draft);
        essay.Status = EssayStatus.Draft;
        essay.UpdatedAt = now;

        // The unique (essay, number) index refuses a second new draft made at the same moment
        await _essays.SaveChangesAsync();

        return await ToDtoAsync(essay);
    }

    private async Task<EssayDto> ToDtoAsync(Essay essay)
    {
        var review = await _essays.GetLatestReviewAsync(essay.Id);
        var links = review is null ? null
            : await _essays.GetCorrectionLinksAsync(review.Corrections.Select(x => x.Id).ToList(), _user.UserId);
        var scores = await _essays.GetDraftScoresAsync(essay.Id);
        return EssayMapper.ToDto(essay, review, essay.Material?.Title, links, scores, _time.GetUtcNow().UtcDateTime,
            _options.LocksOnExpiry ? "Lock" : "Overtime", await ChallengeAvailableAsync(essay));
    }

    public async Task<EssayDto?> StartExamAsync(Guid essayId, Guid draftId)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        var draft = essay?.Drafts.FirstOrDefault(x => x.Id == draftId);
        if (essay is null || draft is null) return null;

        if (essay.TimeLimitMinutes is not { } minutes)
            throw new BadRequestException("This essay has no time limit for exam mode");
        if (draft.SubmittedAt is not null)
            throw new ConflictException("This draft was sent for a review already");

        // Started once: a second start, another tab or a refresh keep the same end
        if (draft.ExamStartedAt is null)
        {
            var now = ToDatabasePrecision(_time.GetUtcNow().UtcDateTime);
            draft.ExamStartedAt = now;
            draft.ExamEndsAt = now.AddMinutes(minutes);
            await _essays.SaveChangesAsync();
        }

        return await ToDtoAsync(essay);
    }

    // PostgreSQL stores timestamps at microsecond precision while DateTime keeps
    // 100-ns ticks; truncate so a value returned from memory equals a later DB read.
    private static DateTime ToDatabasePrecision(DateTime value) =>
        value.AddTicks(-(value.Ticks % 10));

    public async Task<EssayDto?> TakeChallengeAsync(Guid essayId, Guid draftId)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        var draft = essay?.Drafts.FirstOrDefault(x => x.Id == draftId);
        if (essay is null || draft is null) return null;

        if (draft.ChallengeWords is null)
        {
            if (draft.SubmittedAt is not null) throw new ConflictException("This draft was sent for a review already");
            if (draft.ExamStartedAt is not null) throw new BadRequestException("There are no helpers in exam mode");

            var materialId = await ChallengeMaterialAsync(essay);
            var words = materialId is { } id
                ? await _essays.GetChallengeWordsAsync(id, _user.UserId, _time.GetUtcNow().UtcDateTime, ChallengeSize)
                : [];
            if (words.Count < ChallengeSize)
                throw new BadRequestException($"The challenge needs at least {ChallengeSize} words in the essay's material");

            draft.ChallengeWords = EssayJson.ToDocument(words);
            await _essays.SaveChangesAsync();
        }

        return await ToDtoAsync(essay);
    }

    public const int ChallengeSize = 3;

    // Words come from the essay's material (decision 6), or from the language's "From my essays" material
    private async Task<Guid?> ChallengeMaterialAsync(Essay essay) =>
        essay.MaterialId ?? (essay.Language is { } language ? await _essays.GetAutoMaterialAsync(_user.UserId, language) : null);

    private async Task<bool> ChallengeAvailableAsync(Essay essay)
    {
        var draft = essay.Drafts.OrderBy(x => x.VersionNumber).Last();
        if (draft.SubmittedAt is not null || draft.ExamStartedAt is not null || draft.ChallengeWords is not null) return false;
        return await ChallengeMaterialAsync(essay) is { } id && await _essays.CountChallengeWordsAsync(id, _user.UserId) >= ChallengeSize;
    }

    public async Task<EssayDraftWithReviewDto?> GetDraftAsync(Guid essayId, Guid draftId)
    {
        var essay = await _essays.GetAsync(essayId, _user.UserId);
        var draft = essay?.Drafts.FirstOrDefault(x => x.Id == draftId);
        if (draft is null) return null;

        var review = await _essays.GetCompletedReviewAsync(draft.Id);
        var links = review is null ? null
            : await _essays.GetCorrectionLinksAsync(review.Corrections.Select(x => x.Id).ToList(), _user.UserId);
        return new EssayDraftWithReviewDto { Draft = EssayMapper.ToDto(draft), Review = review is null ? null : EssayMapper.ToDto(review, links) };
    }

    private static EssayFormat? ParseFormat(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return EssayFormat.TryParse(code, out var format) ? format : throw new BadRequestException("Unknown essay format");
    }

    private static string? ParseLanguage(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null
        : EssayLanguages.IsKnown(code.Trim()) ? code.Trim()
        : throw new BadRequestException("Unknown essay language");

    private static string? ParseLevel(string? level) =>
        string.IsNullOrWhiteSpace(level) ? null
        : EssayRules.IsLevel(level.Trim()) ? level.Trim()
        : throw new BadRequestException("Unknown level");

    private static string? ParseTask(string? task)
    {
        var normalized = EssayRules.NormalizeTask(task);
        if (normalized?.Length > Essay.MaxTaskLength)
            throw new BadRequestException($"The essay task is longer than {Essay.MaxTaskLength} characters");
        return normalized is null ? null : EssayText.Normalize(normalized);
    }

    private static string? Title(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var trimmed = title.Trim();
        if (trimmed.Length > Essay.MaxTitleLength)
            throw new BadRequestException($"Essay title is longer than {Essay.MaxTitleLength} characters");
        return trimmed;
    }

    private static EssayTaskType DefaultTaskType(EssayFormat? format) => format?.Kind switch
    {
        EssayKind.Essay => EssayTaskType.Essay,
        EssayKind.Letter => EssayTaskType.FormalLetter,
        _ => EssayTaskType.Essay,
    };

    private static int? Positive(int? value) => value is > 0 and <= 10_000 ? value : null;

    private static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
}

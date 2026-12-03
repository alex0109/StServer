using Application.DTOs.Material;
using Application.DTOs.Onboarding;
using Application.DTOs.Profile;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Languages;
using Application.Library;
using Application.Materials;
using Application.Onboarding;
using Application.Statistics;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Onboarding;

namespace Application.Services;

// "Set Studytracker up for you": a few answers, then a first material from the library or a template.
// New users get it by themselves, others are offered it on Today; nobody has to finish it
public class OnboardingService : IOnboardingService
{
    public const int CurrentVersion = 1;
    private const int MaxStep = 10;
    private const int MaxYearsAhead = 5;
    private const int LibraryCandidates = 50;

    private readonly IOnboardingRepository _repo;
    private readonly IUserContext _user;
    private readonly OnboardingOptions _options;
    private readonly ILibraryService _library;
    private readonly IMaterialService _materials;
    private readonly IDeadlineService _deadlines;
    private readonly IUserProfileService _profiles;
    private readonly IUserTimeZoneProvider _timeZones;
    private readonly TimeProvider _time;

    public OnboardingService(
        IOnboardingRepository repo,
        IUserContext user,
        OnboardingOptions options,
        ILibraryService library,
        IMaterialService materials,
        IDeadlineService deadlines,
        IUserProfileService profiles,
        IUserTimeZoneProvider timeZones,
        TimeProvider time)
    {
        _repo = repo;
        _user = user;
        _options = options;
        _library = library;
        _materials = materials;
        _deadlines = deadlines;
        _profiles = profiles;
        _timeZones = timeZones;
        _time = time;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task<OnboardingStateDto> GetAsync()
    {
        if (!_options.IsOnFor(_user.UserId)) return new OnboardingStateDto { Enabled = false };

        var row = await _repo.GetAsync(_user.UserId);
        return await StateAsync(row);
    }

    public async Task<OnboardingStateDto> SaveAsync(OnboardingAnswersDto dto)
    {
        EnsureOn();
        var answers = await CheckAsync(dto);
        var row = await EnsureRowAsync();

        row.Step = answers.Step;
        row.Subject = answers.Subject;
        row.TargetLanguage = answers.TargetLanguage;
        row.NativeLanguage = answers.NativeLanguage;
        row.Goal = answers.Goal;
        row.ExamFormat = answers.ExamFormat;
        row.ExamDate = answers.ExamDate;
        row.Level = answers.Level;
        row.Version = CurrentVersion;
        row.UpdatedAt = Now;
        await _repo.SaveChangesAsync();

        // The languages go to the profile too: dictionaries, translations and explanations use them
        if (answers.Subject == OnboardingSubject.Language && (answers.TargetLanguage is not null || answers.NativeLanguage is not null))
        {
            await _profiles.UpdateAsync(new ProfileUpdateDto
            {
                StudyLanguage = answers.TargetLanguage,
                NativeLanguage = answers.NativeLanguage,
            });
        }

        return await StateAsync(row);
    }

    public async Task<OnboardingRecommendationsDto> GetRecommendationsAsync()
    {
        EnsureOn();
        var row = await _repo.GetAsync(_user.UserId) ?? new OnboardingProfile { UserId = _user.UserId };
        var candidates = row.TargetLanguage is { } language
            ? await _repo.GetLibraryItemsAsync(language, LibraryCandidates)
            : [];

        return new OnboardingRecommendationsDto
        {
            Items = OnboardingRecommender.Pick(row, candidates)
                .Select(x => LibraryRules.ToSummaryDto(x, _user.UserId, isImported: false))
                .ToList(),
            TemplateType = OnboardingRecommender.TemplateType(row),
            HasMaterial = await _repo.HasMaterialsAsync(_user.UserId),
        };
    }

    public async Task<OnboardingSetupResultDto> SetupAsync(OnboardingSetupDto dto)
    {
        EnsureOn();
        var row = await EnsureRowAsync();

        // Done before: the same material, nothing new
        if (row.MaterialId is { } chosen && await _repo.MaterialExistsAsync(chosen, _user.UserId))
            return new OnboardingSetupResultDto { MaterialId = chosen };

        OnboardingSetupResultDto result;
        if (dto.LibraryItemId is { } itemId)
        {
            // "Start learning": an existing copy opens again, otherwise one is made (the library limit applies)
            var start = await _library.StartAsync(itemId) ?? throw new KeyNotFoundException("Library material not found");
            result = new OnboardingSetupResultDto { MaterialId = start.MaterialId, FromLibrary = true };
        }
        else
        {
            var type = dto.MaterialType ?? OnboardingRecommender.TemplateType(row);
            if (string.IsNullOrWhiteSpace(dto.Title)) throw new BadRequestException("Give the material a title");

            var created = await _materials.CreateAsync(new MaterialCreateDto
            {
                Title = dto.Title.Trim(),
                Type = type,
                Status = MaterialStatus.inprocess,
                RequestId = dto.RequestId,
            });
            result = new OnboardingSetupResultDto
            {
                MaterialId = created.Id,
                FirstScreen = created.FirstScreen,
                StartNoteId = created.StartNoteId,
                StartDictionaryId = created.StartDictionaryId,
            };
        }

        // The exam date is what the material is learnt by; a date gone by meanwhile is left out
        if (row.Goal == OnboardingGoal.Exam && row.ExamDate is { } examDate && examDate >= await TodayAsync())
            result.DeadlineSet = await _deadlines.SetAsync(result.MaterialId, examDate);

        row.MaterialId = result.MaterialId;
        row.UpdatedAt = Now;
        await _repo.SaveChangesAsync();

        return result;
    }

    public Task<OnboardingStateDto> CompleteAsync() => MarkAsync(row => row.CompletedAt ??= Now);

    public Task<OnboardingStateDto> SkipAsync() => MarkAsync(row => row.SkippedAt ??= Now);

    public Task<OnboardingStateDto> DismissCardAsync() => MarkAsync(row => row.CardDismissedAt ??= Now);

    public Task<OnboardingStatsDto> GetStatsAsync() => _repo.GetStatsAsync();

    private async Task<OnboardingStateDto> MarkAsync(Action<OnboardingProfile> mark)
    {
        EnsureOn();
        var row = await EnsureRowAsync();
        mark(row);
        row.UpdatedAt = Now;
        await _repo.SaveChangesAsync();
        return await StateAsync(row);
    }

    private async Task<OnboardingStateDto> StateAsync(OnboardingProfile? row)
    {
        var hasMaterial = await _repo.HasMaterialsAsync(_user.UserId);
        var done = row?.CompletedAt is not null || row?.SkippedAt is not null;
        var dismissed = row?.CardDismissedAt is not null;

        return new OnboardingStateDto
        {
            Enabled = true,
            // Nobody with materials is made to go through it: they get the card instead
            ShowFlow = !done && !hasMaterial,
            ShowCard = !done && hasMaterial && !dismissed,
            HasMaterial = hasMaterial,
            Step = row?.Step ?? 0,
            Subject = row?.Subject,
            TargetLanguage = row?.TargetLanguage,
            NativeLanguage = row?.NativeLanguage,
            Goal = row?.Goal,
            ExamFormat = row?.ExamFormat,
            ExamDate = row?.ExamDate,
            Level = row?.Level,
            MaterialId = row?.MaterialId,
            CompletedAt = row?.CompletedAt,
            SkippedAt = row?.SkippedAt,
            CardDismissedAt = row?.CardDismissedAt,
        };
    }

    private async Task<OnboardingAnswersDto> CheckAsync(OnboardingAnswersDto dto)
    {
        if (dto.Subject is { } subject && !Enum.IsDefined(subject)) throw new BadRequestException("Unknown subject");
        if (dto.Goal is { } goal && !Enum.IsDefined(goal)) throw new BadRequestException("Unknown goal");

        var target = Language(dto.TargetLanguage);
        var native = Language(dto.NativeLanguage);
        var level = string.IsNullOrWhiteSpace(dto.Level) ? null : dto.Level.Trim().ToUpperInvariant();
        if (level is not null && !LibraryLabels.Levels.Contains(level))
            throw new BadRequestException("The level is one of A1, A2, B1, B2, C1, C2");

        string? exam = null;
        if (!string.IsNullOrWhiteSpace(dto.ExamFormat))
        {
            if (!Enum.TryParse<EssayExam>(dto.ExamFormat.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                throw new BadRequestException("Unknown exam");
            exam = parsed.ToString();
        }

        if (dto.ExamDate is { } date)
        {
            // The learner's own today: far from UTC the server's date is off by one
            var today = await TodayAsync();
            if (date < today) throw new BadRequestException("The exam date has passed: choose today or a later day");
            if (date > today.AddYears(MaxYearsAhead)) throw new BadRequestException("The exam date is more than five years away");
        }

        var isLanguage = dto.Subject == OnboardingSubject.Language;
        return new OnboardingAnswersDto
        {
            Step = Math.Clamp(dto.Step, 0, MaxStep),
            Subject = dto.Subject,
            // A level and the languages are about a language only
            TargetLanguage = isLanguage ? target : null,
            NativeLanguage = isLanguage ? native : null,
            Level = isLanguage ? level : null,
            Goal = dto.Goal,
            ExamFormat = dto.Goal == OnboardingGoal.Exam ? exam : null,
            ExamDate = dto.Goal == OnboardingGoal.Exam ? dto.ExamDate : null,
        };
    }

    private static string? Language(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var trimmed = code.Trim();
        if (!LanguageCodes.IsKnown(trimmed)) throw new BadRequestException("Unknown language: choose one from the list, or \"other\"");
        return trimmed;
    }

    private async Task<DateOnly> TodayAsync() =>
        UserTimeZone.LocalDate(Now, await _timeZones.GetAsync(_user.UserId));

    private async Task<OnboardingProfile> EnsureRowAsync()
    {
        if (await _repo.GetAsync(_user.UserId) is { } row) return row;

        row = new OnboardingProfile { UserId = _user.UserId, Version = CurrentVersion, CreatedAt = Now, UpdatedAt = Now };
        await _repo.AddAsync(row);
        return row;
    }

    private void EnsureOn()
    {
        if (!_options.IsOnFor(_user.UserId)) throw new KeyNotFoundException("Onboarding is off");
    }
}

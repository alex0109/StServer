using EssayReview = Application.Essays.EssayReview;
using Application.Ai.Text;
using Application.DTOs.MaterialHistory;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.MaterialHistory;
using Application.MaterialHistory.Milestones;
using Application.Statistics;
using Domain.Entities;

namespace Application.Services;

// Reads a material's history for its owner. Every number comes from the shared definitions
// (MaterialDays, MaterialMastery, StudyCalendar, HistoryInsights); nothing is counted here
public class MaterialHistoryService : IMaterialHistoryService
{
    // A year of days unless asked otherwise; two at most per request
    public const int DefaultDays = 365;
    public const int MaxDays = 731;

    private readonly IMaterialRepository _materials;
    private readonly IMaterialHistoryRepository _history;
    private readonly IMilestoneRepository _milestones;
    private readonly IMilestoneEvaluator _evaluator;
    private readonly IMaterialDailyStatService _days;
    private readonly IUserTimeZoneProvider _timeZones;
    private readonly IUserContext _user;
    private readonly MaterialHistoryOptions _options;
    private readonly TimeProvider _time;

    public MaterialHistoryService(
        IMaterialRepository materials,
        IMaterialHistoryRepository history,
        IMilestoneRepository milestones,
        IMilestoneEvaluator evaluator,
        IMaterialDailyStatService days,
        IUserTimeZoneProvider timeZones,
        IUserContext user,
        MaterialHistoryOptions options,
        TimeProvider time)
    {
        _materials = materials;
        _history = history;
        _milestones = milestones;
        _evaluator = evaluator;
        _days = days;
        _timeZones = timeZones;
        _user = user;
        _options = options;
        _time = time;
    }

    public FeaturesDto GetFeatures() => new()
    {
        MaterialHistory = _options.IsOnFor(_user.UserId),
        ShareCards = _options.CardsOnFor(_user.UserId),
    };

    public async Task<MaterialHistoryDto?> GetAsync(Guid materialId, DateOnly? from, DateOnly? to)
    {
        var userId = _user.UserId;
        var material = await OwnMaterialAsync(materialId);
        if (material is null) return null;

        var timeZone = await _timeZones.GetAsync(userId);
        var now = _time.GetUtcNow().UtcDateTime;
        var today = UserTimeZone.LocalDate(now, timeZone);

        var rangeTo = to ?? today;
        var rangeFrom = from ?? rangeTo.AddDays(-(DefaultDays - 1));
        if (rangeFrom > rangeTo || rangeTo.DayNumber - rangeFrom.DayNumber + 1 > MaxDays)
            throw new BadRequestException($"The range must run forward and cover at most {MaxDays} days");

        // Stored days, with today replaced by its live value: the job may be up to a quarter of an hour behind
        var live = await _days.TodayAsync(userId, materialId);
        var days = (await _history.GetDaysAsync(userId, materialId))
            .Where(x => x.LocalDate != today)
            .Select(ToDayDto)
            .Concat(live.IsEmpty ? [] : [ToDayDto(live)])
            .OrderBy(x => x.Date)
            .ToList();

        var items = await _history.GetMasteryItemsAsync(materialId);
        var reviews = await _history.GetItemReviewsAsync(materialId);
        var events = await _history.GetMaterialActivityAsync(userId, materialId);
        var context = MilestoneContext.Build(materialId, timeZone, now, events.Select(MaterialActivities.ToPoint), items, reviews);
        var studyDays = context.Days.Select(x => x.Date).ToHashSet();
        var streak = StudyCalendar.Streak(studyDays, today);

        var milestones = await _milestones.GetAsync(userId, materialId);
        var recordedSince = await _milestones.GetLiveSinceAsync(userId);

        return new MaterialHistoryDto
        {
            MaterialId = materialId,
            Today = today,
            From = rangeFrom,
            To = rangeTo,
            RecordedSince = recordedSince,
            // Part of its history was rebuilt from older rows, which may have lost deleted words and earlier checks
            IsPartial = events.Any(x => x.IsBackfilled),
            Summary = new MaterialHistorySummaryDto
            {
                ActiveSeconds = days.Sum(x => x.ActiveSeconds),
                Sessions = days.Sum(x => x.Sessions),
                ActiveDays = studyDays.Count,
                QuestionsAnswered = days.Sum(x => x.QuestionsAnswered),
                QuestionsCorrect = days.Sum(x => x.QuestionsCorrect),
                CardsReviewed = days.Sum(x => x.CardsReviewed),
                CardsRemembered = days.Sum(x => x.CardsRemembered),
                WordsAdded = days.Sum(x => x.WordsAdded),
                WordsLearned = context.WordsLearnedAt.Count,
                EssaysChecked = days.Sum(x => x.EssaysChecked),
                MasteryPercent = live.MasteryPercent,
                CurrentStreakDays = streak.Current,
                LongestStreakDays = streak.Longest,
                FirstStudiedOn = context.Days.Count == 0 ? null : context.Days[0].Date,
                LastStudiedOn = context.Days.Count == 0 ? null : context.Days[^1].Date,
            },
            Days = days.Where(x => x.Date >= rangeFrom && x.Date <= rangeTo).ToList(),
            Timeline = milestones.OrderByDescending(x => x.AchievedAt).Select(ToDto).ToList(),
            HardestWords = await HardestWordsAsync(items, reviews),
            Essays = await EssaysAsync(materialId),
            Wreath = ToDto(Wreath.Of(milestones)),
        };
    }

    public async Task<MaterialMilestonesDto?> GetMilestonesAsync(Guid materialId, DateTime? since)
    {
        var userId = _user.UserId;
        if (await OwnMaterialAsync(materialId) is null) return null;

        await _evaluator.EvaluateAsync(userId, materialId);
        var milestones = await _milestones.GetAsync(userId, materialId);

        return new MaterialMilestonesDto
        {
            Milestones = milestones
                .Where(x => since is null || x.CreatedAt > since)
                .OrderBy(x => x.AchievedAt)
                .Select(ToDto)
                .ToList(),
            Wreath = ToDto(Wreath.Of(milestones)),
        };
    }

    // Owner only: someone else's material is "not found", the same as one that doesn't exist
    private async Task<Material?> OwnMaterialAsync(Guid materialId)
    {
        if (!_options.IsOnFor(_user.UserId)) return null;

        return await _materials.GetByIdAsync(materialId, _user.UserId);
    }

    private async Task<List<HardWordDto>> HardestWordsAsync(IReadOnlyList<MasteryItem> items, IReadOnlyList<ItemReview> reviews)
    {
        var words = items.Where(x => x.IsWord).Select(x => x.ItemId).ToHashSet();
        var hardest = HistoryInsights.HardestWords(reviews.Where(x => words.Contains(x.ItemId)));
        if (hardest.Count == 0) return [];

        var entries = (await _history.GetWordsAsync(hardest.Select(x => x.EntryId).ToList())).ToDictionary(x => x.Id);

        return hardest
            .Where(x => entries.ContainsKey(x.EntryId))
            .Select(x => new HardWordDto
            {
                EntryId = x.EntryId,
                Term = entries[x.EntryId].Term,
                Translation = entries[x.EntryId].Translation,
                Misses = x.Misses,
                Answers = x.Answers,
            })
            .ToList();
    }

    private async Task<EssayEvolutionDto> EssaysAsync(Guid materialId)
    {
        // Essays of the essays section first; essay notes only while they are not moved yet
        var reviewed = await _history.GetReviewedEssaysAsync(materialId);
        var moved = reviewed.Where(x => x.LegacyNoteId is not null).Select(x => x.LegacyNoteId!.Value).ToHashSet();

        var essays = (await _history.GetCheckedEssaysAsync(materialId))
            .Where(note => !moved.Contains(note.Id))
            .Select(note => (Note: note, Review: EssayRules.FromDocument(note.EssayReview)))
            .Where(x => x.Review is not null)
            .Select(x => ToDto(x.Note, x.Review!))
            .Concat(reviewed.Select(ToDto))
            .OrderBy(x => x.WrittenAt)
            .ToList();

        return new EssayEvolutionDto
        {
            First = essays.Count > 0 ? essays[0] : null,
            Latest = essays.Count > 1 ? essays[^1] : null,
        };
    }

    private static EssaySnapshotDto ToDto(ReviewedEssayRow essay)
    {
        var text = HistoryInsights.Essay(essay.Text);

        return new EssaySnapshotDto
        {
            NoteId = essay.LegacyNoteId ?? essay.EssayId,
            EssayId = essay.EssayId,
            Title = essay.Title,
            WrittenAt = essay.CreatedAt,
            CheckedAt = essay.ReviewedAt,
            WordCount = text.WordCount,
            UniqueWords = text.UniqueWords,
            Score = essay.Score,
            Errors = essay.Errors,
            Format = essay.Format,
            ExamResult = essay.ExamResult,
        };
    }

    private static EssaySnapshotDto ToDto(Note note, EssayReview review)
    {
        var text = HistoryInsights.Essay(RichTextConverter.ToPlainText(note.TextContent));

        return new EssaySnapshotDto
        {
            NoteId = note.Id,
            Title = note.Title,
            WrittenAt = note.CreatedAt,
            CheckedAt = review.CheckedAt,
            WordCount = text.WordCount,
            UniqueWords = text.UniqueWords,
            Score = review.Score,
            Errors = review.Corrections.Count,
            Format = review.Format,
            ExamResult = review.ExamResult,
        };
    }

    private static MaterialHistoryDayDto ToDayDto(MaterialDailyStat x) => new()
    {
        Date = x.LocalDate, Events = x.Events, ActiveSeconds = x.ActiveSeconds, Sessions = x.Sessions,
        QuestionsAnswered = x.QuestionsAnswered, QuestionsCorrect = x.QuestionsCorrect, CardsReviewed = x.CardsReviewed,
        CardsRemembered = x.CardsRemembered, WordsAdded = x.WordsAdded, WordsLearned = x.WordsLearned,
        EssaysChecked = x.EssaysChecked, MasteryPercent = x.MasteryPercent,
    };

    private static MaterialHistoryDayDto ToDayDto(MaterialDay x) => new()
    {
        Date = x.Date, Events = x.Events, ActiveSeconds = x.ActiveSeconds, Sessions = x.Sessions,
        QuestionsAnswered = x.QuestionsAnswered, QuestionsCorrect = x.QuestionsCorrect, CardsReviewed = x.CardsReviewed,
        CardsRemembered = x.CardsRemembered, WordsAdded = x.WordsAdded, WordsLearned = x.WordsLearned,
        EssaysChecked = x.EssaysChecked, MasteryPercent = x.MasteryPercent,
    };

    private static MilestoneDto ToDto(MaterialMilestone x) => new()
    {
        Id = x.Id, Type = x.Type, Threshold = x.Threshold, AchievedAt = x.AchievedAt, IsBackfilled = x.IsBackfilled,
        AwardedAt = x.CreatedAt,
    };

    private static WreathDto ToDto(WreathState x) => new()
    {
        Leaves = x.Leaves, MaxLeaves = x.MaxLeaves, IsClosed = x.IsClosed, HasGoldLeaf = x.HasGoldLeaf,
    };
}

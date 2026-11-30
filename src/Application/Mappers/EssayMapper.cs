using Application.DTOs.Essay;
using Application.Essays;
using Domain.Entities;
using EssayReview = Domain.Entities.EssayReview;

namespace Application.Mappers;

public static class EssayMapper
{
    public static EssayDto ToDto(Essay essay, EssayReview? review, string? materialTitle,
        IReadOnlyDictionary<Guid, Application.Interfaces.CorrectionLinks>? links = null,
        IReadOnlyDictionary<Guid, int>? scores = null,
        DateTime? serverTime = null,
        string examOnExpiry = "Overtime",
        bool challengeAvailable = false)
    {
        var drafts = essay.Drafts.OrderBy(x => x.VersionNumber).ToList();
        var current = drafts[^1];

        return new EssayDto
        {
            Id = essay.Id,
            Title = essay.Title,
            Language = essay.Language,
            Level = essay.Level,
            TaskType = essay.TaskType,
            Format = essay.Format,
            Task = essay.Task,
            PromptId = essay.PromptId,
            MinWords = essay.MinWords,
            MaxWords = essay.MaxWords,
            TimeLimitMinutes = essay.TimeLimitMinutes,
            MaterialId = essay.MaterialId,
            MaterialTitle = materialTitle,
            Status = essay.Status,
            Draft = ToDto(current),
            Drafts = drafts.Select(x => new EssayDraftSummaryDto
            {
                Id = x.Id,
                VersionNumber = x.VersionNumber,
                WordCount = x.WordCount,
                SubmittedAt = x.SubmittedAt,
                Score = scores?.GetValueOrDefault(x.Id),
            }).ToList(),
            Review = review is null ? null : ToDto(review, links),
            CreatedAt = essay.CreatedAt,
            UpdatedAt = essay.UpdatedAt,
            ServerTime = serverTime ?? DateTime.UtcNow,
            ExamOnExpiry = examOnExpiry,
            ChallengeAvailable = challengeAvailable,
        };
    }

    public static EssayDraftDto ToDto(EssayDraft draft) => new()
    {
        Id = draft.Id,
        VersionNumber = draft.VersionNumber,
        Text = draft.Text,
        WordCount = draft.WordCount,
        Version = draft.Version,
        SubmittedAt = draft.SubmittedAt,
        UpdatedAt = draft.UpdatedAt,
        ExamStartedAt = draft.ExamStartedAt,
        ExamEndsAt = draft.ExamEndsAt,
        ChallengeWords = EssayJson.ReadList<ChallengeWordDto>(draft.ChallengeWords),
    };

    public static EssayReviewDto ToDto(EssayReview review, IReadOnlyDictionary<Guid, Application.Interfaces.CorrectionLinks>? links = null) => new()
    {
        Id = review.Id,
        DraftId = review.DraftId,
        Status = review.Status,
        RejectReason = review.RejectReason,
        Score = review.OverallScore,
        Criteria = EssayJson.ReadList<EssayCriterionScore>(review.Criteria)
            .Select(x => new EssayCriterionDto { Criterion = x.Criterion, Score = x.Score, Comment = x.Comment, Band = x.Band })
            .ToList(),
        Strengths = EssayJson.ReadList<string>(review.Strengths),
        Improvements = EssayJson.ReadList<string>(review.Improvements),
        Corrections = review.Corrections
            .OrderBy(x => x.Position)
            .Select(x => new EssayCorrectionDto
            {
                Id = x.Id,
                Start = x.StartOffset,
                End = x.EndOffset,
                Original = x.OriginalText,
                Suggestion = x.SuggestedText,
                Explanation = x.Explanation,
                Category = x.Category,
                RuleCode = x.RuleCode,
                Severity = x.Severity,
                DictionaryEntryId = links?.GetValueOrDefault(x.Id)?.DictionaryEntryId,
                QuestionId = links?.GetValueOrDefault(x.Id)?.QuestionId,
            })
            .ToList(),
        Format = review.Format,
        ExamResult = review.ExamResult,
        FeedbackLanguage = review.FeedbackLanguage,
        IsTextTruncated = review.IsTextTruncated,
        IsLegacy = review.IsLegacy,
        IsOutdated = review.IsOutdated,
        WrittenOvertime = review.WrittenOvertime,
        UsedChallengeWords = EssayJson.ReadList<string>(review.UsedChallengeWords),
        CreatedAt = review.CreatedAt,
        CompletedAt = review.CompletedAt,
    };

    public static EssayPromptDto ToDto(EssayPrompt prompt) => new()
    {
        Id = prompt.Id,
        Title = prompt.Title,
        Text = prompt.Text,
        Language = prompt.Language,
        Level = prompt.Level,
        TaskType = prompt.TaskType,
        Format = prompt.Format,
        MinWords = prompt.MinWords,
        MaxWords = prompt.MaxWords,
        TimeLimitMinutes = prompt.TimeLimitMinutes,
    };

    public static EssayPromptAdminDto ToAdminDto(EssayPrompt prompt) => new()
    {
        Id = prompt.Id,
        SeedKey = prompt.SeedKey,
        Title = prompt.Title,
        Text = prompt.Text,
        Language = prompt.Language,
        Level = prompt.Level,
        TaskType = prompt.TaskType,
        Format = prompt.Format,
        MinWords = prompt.MinWords,
        MaxWords = prompt.MaxWords,
        TimeLimitMinutes = prompt.TimeLimitMinutes,
        IsActive = prompt.IsActive,
        CreatedAt = prompt.CreatedAt,
        UpdatedAt = prompt.UpdatedAt,
    };
}

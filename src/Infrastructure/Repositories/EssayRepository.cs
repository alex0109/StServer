using Application.DTOs.Essay;
using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Essay;
using Domain.Utility.Note;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class EssayRepository : IEssayRepository
{
    private readonly AppDbContext _db;

    public EssayRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<List<EssayListItemDto>> ListAsync(Guid userId, string? language, EssayStatus? status, EssayTaskType? taskType, Guid? materialId)
    {
        var query = _db.Essays.AsNoTracking().Where(x => x.UserId == userId);
        if (language is not null) query = query.Where(x => x.Language == language);
        if (status is not null) query = query.Where(x => x.Status == status);
        if (taskType is not null) query = query.Where(x => x.TaskType == taskType);
        if (materialId is not null) query = query.Where(x => x.MaterialId == materialId);

        return await query
            .OrderByDescending(x => x.UpdatedAt)
            .Select(x => new
            {
                Essay = x,
                MaterialTitle = x.Material != null ? x.Material.Title : null,
                Draft = x.Drafts.OrderByDescending(d => d.VersionNumber).Select(d => new { d.WordCount }).First(),
                Review = x.Drafts
                    .SelectMany(d => d.Reviews)
                    .Where(r => r.Status == EssayReviewStatus.Completed)
                    .OrderByDescending(r => r.Draft.VersionNumber).ThenByDescending(r => r.CreatedAt)
                    .Select(r => new { r.OverallScore, r.ExamResult })
                    .FirstOrDefault(),
            })
            .Select(x => new EssayListItemDto
            {
                Id = x.Essay.Id,
                Title = x.Essay.Title,
                Language = x.Essay.Language,
                Level = x.Essay.Level,
                TaskType = x.Essay.TaskType,
                Format = x.Essay.Format,
                Status = x.Essay.Status,
                MaterialId = x.Essay.MaterialId,
                MaterialTitle = x.MaterialTitle,
                WordCount = x.Draft.WordCount,
                Score = x.Review != null ? x.Review.OverallScore : null,
                ExamResult = x.Review != null ? x.Review.ExamResult : null,
                CreatedAt = x.Essay.CreatedAt,
                UpdatedAt = x.Essay.UpdatedAt,
            })
            .ToListAsync();
    }

    public Task<Essay?> GetAsync(Guid essayId, Guid userId) =>
        _db.Essays
            .Include(x => x.Drafts)
            .Include(x => x.Material)
            .FirstOrDefaultAsync(x => x.Id == essayId && x.UserId == userId);

    public Task<EssayReview?> GetLatestReviewAsync(Guid essayId) =>
        _db.EssayReviews
            .AsNoTracking()
            .Include(x => x.Corrections)
            .Where(x => x.Draft.EssayId == essayId && x.Draft.SubmittedAt != null)
            .OrderByDescending(x => x.Draft.VersionNumber)
            .ThenByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync();

    public async Task AddAsync(Essay essay) => await _db.Essays.AddAsync(essay);

    public void Remove(Essay essay) => _db.Essays.Remove(essay);

    public void AddDraft(EssayDraft draft) => _db.EssayDrafts.Add(draft);

    public async Task<bool> TrySaveDraftAsync(Guid draftId, int expectedVersion, string text, int wordCount, DateTime now)
    {
        var rows = await _db.EssayDrafts
            .Where(x => x.Id == draftId && x.Version == expectedVersion && x.SubmittedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Text, text)
                .SetProperty(x => x.WordCount, wordCount)
                .SetProperty(x => x.Version, x => x.Version + 1)
                .SetProperty(x => x.UpdatedAt, now));
        return rows == 1;
    }

    public Task<EssayDraft?> GetDraftAsync(Guid draftId) =>
        _db.EssayDrafts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == draftId);

    public Task TouchAsync(Guid essayId, DateTime now) =>
        _db.Essays.Where(x => x.Id == essayId).ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, now));

    public Task<string?> GetMaterialTitleAsync(Guid materialId, Guid userId) =>
        _db.Materials.AsNoTracking()
            .Where(x => x.Id == materialId && x.UserId == userId)
            .Select(x => x.Title)
            .FirstOrDefaultAsync();

    public Task<string?> GetStudyLanguageAsync(Guid userId) =>
        _db.UserProfiles.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => x.StudyLanguage)
            .FirstOrDefaultAsync();

    public Task<List<EssayNoteRow>> GetEssayNotesAsync(Guid? afterId, int take)
    {
        var query = _db.Notes.AsNoTracking().Where(x => x.Type == NoteType.essay);
        if (afterId is { } after) query = query.Where(x => x.Id.CompareTo(after) > 0);

        return query
            .OrderBy(x => x.Id)
            .Take(take)
            .Select(x => new EssayNoteRow(x.Id, x.UserId, x.MaterialId, x.Title, x.TextContent, x.EssayTask,
                x.EssayFormat, x.EssayReview, x.CreatedAt, x.UpdatedAt))
            .ToListAsync();
    }

    public async Task<Dictionary<Guid, Essay>> GetByLegacyNotesAsync(IReadOnlyCollection<Guid> noteIds)
    {
        var essays = await _db.Essays
            .Where(x => x.LegacyNoteId != null && noteIds.Contains(x.LegacyNoteId.Value))
            .Include(x => x.Drafts).ThenInclude(d => d.Reviews).ThenInclude(r => r.Corrections)
            .AsSplitQuery()
            .ToListAsync();
        return essays.ToDictionary(x => x.LegacyNoteId!.Value);
    }

    public async Task<Dictionary<Guid, string?>> GetStudyLanguagesAsync(IReadOnlyCollection<Guid> userIds) =>
        await _db.UserProfiles.AsNoTracking()
            .Where(x => userIds.Contains(x.UserId))
            .ToDictionaryAsync(x => x.UserId, x => x.StudyLanguage);

    public async Task<int> DeleteEssayNotesAsync(IReadOnlyCollection<Guid> noteIds)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        // A question's note link cascades: unlinked first, so no question goes with its note
        await _db.Questions
            .Where(q => q.NoteId != null && noteIds.Contains(q.NoteId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.NoteId, (Guid?)null));
        var deleted = await _db.Notes
            .Where(n => noteIds.Contains(n.Id) && n.Type == NoteType.essay)
            .ExecuteDeleteAsync();
        await transaction.CommitAsync();
        return deleted;
    }

    public void RemoveReviews(IEnumerable<EssayReview> reviews) => _db.EssayReviews.RemoveRange(reviews);

    public async Task<Dictionary<Guid, Guid>> GetEssayIdsForNotesAsync(IReadOnlyCollection<Guid> noteIds) =>
        await _db.Essays.AsNoTracking()
            .Where(x => x.LegacyNoteId != null && noteIds.Contains(x.LegacyNoteId.Value))
            .ToDictionaryAsync(x => x.LegacyNoteId!.Value, x => x.Id);

    public Task<EssayReview?> GetLiveReviewAsync(Guid draftId) =>
        _db.EssayReviews.AsNoTracking()
            .Include(x => x.Corrections)
            .FirstOrDefaultAsync(x => x.DraftId == draftId && (x.Status == EssayReviewStatus.Pending || x.Status == EssayReviewStatus.Completed));

    public Task<EssayReview?> FindCompletedReviewByHashAsync(Guid essayId, string textHash, Guid exceptDraftId) =>
        _db.EssayReviews.AsNoTracking()
            .Include(x => x.Corrections)
            .Where(x => x.Draft.EssayId == essayId && x.DraftId != exceptDraftId && x.Draft.TextHash == textHash
                        && x.Status == EssayReviewStatus.Completed && !x.IsOutdated)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync();

    public async Task<bool> TrySubmitDraftAsync(Guid draftId, int expectedVersion, string textHash, DateTime now) =>
        await _db.EssayDrafts
            .Where(x => x.Id == draftId && x.Version == expectedVersion && x.SubmittedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SubmittedAt, now).SetProperty(x => x.TextHash, textHash)) == 1;

    public Task UnsubmitDraftAsync(Guid draftId) =>
        _db.EssayDrafts
            .Where(x => x.Id == draftId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SubmittedAt, (DateTime?)null).SetProperty(x => x.TextHash, (string?)null));

    public async Task<bool> TryAddReviewAsync(EssayReview review)
    {
        _db.EssayReviews.Add(review);
        try
        {
            await _db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            _db.Entry(review).State = EntityState.Detached;
            return false;
        }
    }

    public Task SetReviewUsageAsync(Guid reviewId, Guid usageId) =>
        _db.EssayReviews.Where(x => x.Id == reviewId).ExecuteUpdateAsync(s => s.SetProperty(x => x.AiUsageId, usageId));

    public Task DeleteReviewAsync(Guid reviewId) =>
        _db.EssayReviews.Where(x => x.Id == reviewId).ExecuteDeleteAsync();

    public Task SetStatusAsync(Guid essayId, EssayStatus status, DateTime now) =>
        _db.Essays.Where(x => x.Id == essayId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, status).SetProperty(x => x.UpdatedAt, now));

    public Task<EssayReview?> GetReviewAsync(Guid reviewId, Guid essayId) =>
        _db.EssayReviews.AsNoTracking()
            .Include(x => x.Corrections)
            .FirstOrDefaultAsync(x => x.Id == reviewId && x.Draft.EssayId == essayId);

    public Task<EssayReview?> GetReviewForJobAsync(Guid reviewId) =>
        _db.EssayReviews
            .Include(x => x.Draft).ThenInclude(d => d.Essay)
            .FirstOrDefaultAsync(x => x.Id == reviewId);

    public Task<List<EssayReview>> GetPendingBeforeAsync(DateTime before) =>
        _db.EssayReviews
            .Include(x => x.Draft).ThenInclude(d => d.Essay)
            .Where(x => x.Status == EssayReviewStatus.Pending && x.CreatedAt < before)
            .ToListAsync();

    public Task<List<Guid>> GetPendingUsageIdsAsync(Guid essayId) =>
        _db.EssayReviews.AsNoTracking()
            .Where(x => x.Draft.EssayId == essayId && x.Status == EssayReviewStatus.Pending && x.AiUsageId != null)
            .Select(x => x.AiUsageId!.Value)
            .ToListAsync();

    public async Task<Dictionary<Guid, int>> GetDraftScoresAsync(Guid essayId) =>
        await _db.EssayReviews.AsNoTracking()
            .Where(r => r.Draft.EssayId == essayId && r.Status == EssayReviewStatus.Completed && r.OverallScore != null)
            .GroupBy(r => r.DraftId)
            .Select(g => new { DraftId = g.Key, Score = g.OrderByDescending(r => r.CreatedAt).Select(r => r.OverallScore!.Value).First() })
            .ToDictionaryAsync(x => x.DraftId, x => x.Score);

    public Task<EssayReview?> GetCompletedReviewAsync(Guid draftId) =>
        _db.EssayReviews.AsNoTracking()
            .Include(r => r.Corrections)
            .Where(r => r.DraftId == draftId && r.Status == EssayReviewStatus.Completed)
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync();

    public Task<List<ChallengeWordDto>> GetChallengeWordsAsync(Guid materialId, Guid userId, DateTime now, int take) =>
        _db.DictionaryEntries.AsNoTracking()
            .Where(e => e.Dictionary.MaterialId == materialId && e.Dictionary.UserId == userId && !e.IsArchived)
            .OrderBy(e => e.Progress != null && e.Progress.Due <= now ? 0 : e.Progress != null && e.Progress.Lapses > 0 ? 1 : e.Progress == null ? 2 : 3)
            .ThenByDescending(e => e.Progress != null ? e.Progress.Lapses : 0)
            .ThenBy(e => e.Progress != null ? e.Progress.Stability : 0)
            .ThenBy(e => EF.Functions.Random())
            .Take(take)
            .Select(e => new ChallengeWordDto(e.Id, e.Term, e.Translation))
            .ToListAsync();

    public Task<int> CountChallengeWordsAsync(Guid materialId, Guid userId) =>
        _db.DictionaryEntries.CountAsync(e => e.Dictionary.MaterialId == materialId && e.Dictionary.UserId == userId && !e.IsArchived);

    public async Task<Application.ShareCards.EssayCardInput?> GetEssayCardAsync(Guid essayId, Guid userId)
    {
        var essay = await _db.Essays.AsNoTracking()
            .Where(e => e.Id == essayId && e.UserId == userId)
            .Select(e => new
            {
                e.Language,
                e.Format,
                Drafts = e.Drafts.Count,
                Reviews = e.Drafts.SelectMany(d => d.Reviews)
                    .Where(r => r.Status == EssayReviewStatus.Completed && r.OverallScore != null)
                    .OrderBy(r => r.CompletedAt ?? r.CreatedAt)
                    .Select(r => new { r.OverallScore, r.ExamResult, At = r.CompletedAt ?? r.CreatedAt })
                    .ToList(),
            })
            .FirstOrDefaultAsync();

        return essay is null ? null : new Application.ShareCards.EssayCardInput(essay.Language ?? "", essay.Format, essay.Drafts,
            essay.Reviews.Select(r => new Application.ShareCards.EssayCardReview(r.OverallScore!.Value, r.ExamResult, r.At)).ToList());
    }

    public async Task<List<(Guid EssayId, string? Language, bool Reviewed)>> GetEssayCountsAsync(Guid userId) =>
        (await _db.Essays.AsNoTracking()
            .Where(e => e.UserId == userId)
            .Select(e => new { e.Id, e.Language, Reviewed = e.Drafts.Any(d => d.Reviews.Any(r => r.Status == EssayReviewStatus.Completed)) })
            .ToListAsync())
        .Select(x => (x.Id, x.Language, x.Reviewed))
        .ToList();

    public async Task<List<(Guid ReviewId, Guid EssayId, string Language, string? Format, DateTime ReviewedAt, int Score, string? ExamResult, System.Text.Json.JsonDocument? Criteria)>>
        GetCompletedReviewsAsync(Guid userId, string? language, string? format) =>
        (await _db.EssayReviews.AsNoTracking()
            .Where(r => r.UserId == userId && r.Status == EssayReviewStatus.Completed && r.OverallScore != null && r.Draft.Essay.Language != null
                        && (language == null || r.Draft.Essay.Language == language)
                        && (format == null || r.Format == format))
            .OrderBy(r => r.CompletedAt ?? r.CreatedAt)
            .Select(r => new { r.Id, r.Draft.EssayId, r.Draft.Essay.Language, r.Format, At = r.CompletedAt ?? r.CreatedAt, r.OverallScore, r.ExamResult, r.Criteria })
            .ToListAsync())
        .Select(x => (x.Id, x.EssayId, x.Language!, x.Format, x.At, x.OverallScore!.Value, x.ExamResult, x.Criteria))
        .ToList();

    public async Task<List<(string RuleCode, EssayCorrectionCategory Category, DateTime ReviewedAt)>> GetRuleHitsAsync(Guid userId, string? language, DateTime since) =>
        (await _db.EssayCorrections.AsNoTracking()
            .Where(c => c.Review.UserId == userId && c.Review.Status == EssayReviewStatus.Completed && c.RuleCode != null
                        && c.RuleCode != "other" && (c.Review.CompletedAt ?? c.Review.CreatedAt) >= since
                        && (language == null || c.Review.Draft.Essay.Language == language))
            .Select(c => new { c.RuleCode, c.Category, At = c.Review.CompletedAt ?? c.Review.CreatedAt })
            .ToListAsync())
        .Select(x => (x.RuleCode!, x.Category, x.At))
        .ToList();

    public async Task<bool> TryStartAudioAsync(Guid reviewId) =>
        await _db.EssayReviews
            .Where(r => r.Id == reviewId && (r.AudioStatus == null || r.AudioStatus == EssayAudioStatus.Failed))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AudioStatus, EssayAudioStatus.Generating)) == 1;

    public Task ResetAudioAsync(Guid reviewId) =>
        _db.EssayReviews.Where(r => r.Id == reviewId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AudioStatus, (EssayAudioStatus?)null).SetProperty(r => r.AudioUsageId, (Guid?)null));

    public Task SetAudioUsageAsync(Guid reviewId, Guid usageId) =>
        _db.EssayReviews.Where(r => r.Id == reviewId).ExecuteUpdateAsync(s => s.SetProperty(r => r.AudioUsageId, usageId));

    public Task<EssayReview?> GetReviewForAudioAsync(Guid reviewId) =>
        _db.EssayReviews
            .Include(r => r.Corrections)
            .Include(r => r.Draft).ThenInclude(d => d.Essay)
            .FirstOrDefaultAsync(r => r.Id == reviewId);

    public void AddSpeechUsage(SpeechUsage usage) => _db.SpeechUsages.Add(usage);

    public async Task<List<(string? Path, Guid? UsageId, EssayAudioStatus? Status)>> GetAudioAsync(Guid essayId) =>
        (await _db.EssayReviews.AsNoTracking()
            .Where(r => r.Draft.EssayId == essayId && r.AudioStatus != null)
            .Select(r => new { r.AudioPath, r.AudioUsageId, r.AudioStatus })
            .ToListAsync())
        .Select(x => (x.AudioPath, x.AudioUsageId, x.AudioStatus))
        .ToList();

    public Task<OwnedCorrection?> GetCorrectionAsync(Guid correctionId, Guid userId) =>
        _db.EssayCorrections.AsNoTracking()
            .Where(c => c.Id == correctionId && c.Review.Draft.Essay.UserId == userId)
            .Select(c => new OwnedCorrection(c.Id, c.Review.Draft.EssayId, c.Review.Draft.Essay.MaterialId, c.Review.Draft.Essay.Language,
                c.Category, c.OriginalText, c.SuggestedText, c.Explanation))
            .FirstOrDefaultAsync();

    public Task<ExistingWord?> FindWordAsync(Guid userId, string term)
    {
        var lowered = term.Trim().ToLower();
        return _db.DictionaryEntries.AsNoTracking()
            .Where(e => e.Dictionary.UserId == userId && e.Term.ToLower() == lowered)
            .OrderBy(e => e.CreatedAt)
            .Select(e => new ExistingWord(e.Id, e.Term, e.Translation, e.DictionaryId, e.Dictionary.Title, e.Dictionary.MaterialId,
                e.Dictionary.Material.Title))
            .FirstOrDefaultAsync();
    }

    public async Task<List<(Guid Id, string Title)>> GetDictionariesAsync(Guid materialId, Guid userId) =>
        (await _db.Dictionaries.AsNoTracking()
            .Where(d => d.MaterialId == materialId && d.UserId == userId)
            .OrderBy(d => d.CreatedAt)
            .Select(d => new { d.Id, d.Title })
            .ToListAsync())
        .Select(d => (d.Id, d.Title))
        .ToList();

    public Task<Guid?> GetAutoMaterialAsync(Guid userId, string language) =>
        _db.Materials.AsNoTracking()
            .Where(m => m.UserId == userId && m.AutoEssayLanguage == language)
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync();

    public async Task<bool> TryMarkAutoMaterialAsync(Guid materialId, Guid userId, string language)
    {
        try
        {
            return await _db.Materials
                .Where(m => m.Id == materialId && m.UserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.AutoEssayLanguage, language)) == 1;
        }
        catch (Npgsql.PostgresException exception) when (exception.SqlState == "23505")
        {
            return false;
        }
    }

    public async Task<string> GetInterfaceLanguageAsync(Guid userId) =>
        await _db.UserProfiles.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => p.InterfaceLanguage)
            .FirstOrDefaultAsync() ?? "uk";

    public Task SetEntrySourceAsync(Guid entryId, Guid correctionId) =>
        _db.DictionaryEntries.Where(e => e.Id == entryId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.SourceCorrectionId, correctionId));

    public Task SetQuestionSourceAsync(Guid questionId, Guid correctionId) =>
        _db.Questions.Where(q => q.Id == questionId)
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.SourceCorrectionId, correctionId));

    public async Task<(Guid QuestionId, Guid MaterialId, string MaterialTitle)?> FindCardAsync(Guid correctionId)
    {
        var card = await _db.Questions.AsNoTracking()
            .Where(q => q.SourceCorrectionId == correctionId && q.DeletedAt == null)
            .Select(q => new { q.Id, q.MaterialId, q.Material.Title })
            .FirstOrDefaultAsync();
        return card is null ? null : (card.Id, card.MaterialId, card.Title);
    }

    public async Task<Dictionary<Guid, CorrectionLinks>> GetCorrectionLinksAsync(IReadOnlyCollection<Guid> correctionIds, Guid userId)
    {
        if (correctionIds.Count == 0) return [];

        var words = await _db.DictionaryEntries.AsNoTracking()
            .Where(e => e.SourceCorrectionId != null && correctionIds.Contains(e.SourceCorrectionId.Value) && e.Dictionary.UserId == userId)
            .Select(e => new { Correction = e.SourceCorrectionId!.Value, e.Id })
            .ToListAsync();
        var cards = await _db.Questions.AsNoTracking()
            .Where(q => q.SourceCorrectionId != null && correctionIds.Contains(q.SourceCorrectionId.Value) && q.UserId == userId && q.DeletedAt == null)
            .Select(q => new { Correction = q.SourceCorrectionId!.Value, q.Id })
            .ToListAsync();

        return correctionIds.ToDictionary(id => id, id => new CorrectionLinks(
            words.FirstOrDefault(x => x.Correction == id)?.Id,
            cards.FirstOrDefault(x => x.Correction == id)?.Id));
    }

    public async Task<List<Application.Essays.ReviewedCorrectionRow>> GetReviewedCorrectionsAsync(Guid userId, string? language)
    {
        // The latest completed review of each essay of the language
        var latest = await _db.EssayReviews.AsNoTracking()
            .Where(r => r.UserId == userId && r.Status == EssayReviewStatus.Completed && r.Draft.Essay.Language != null
                        && (language == null || r.Draft.Essay.Language == language))
            .GroupBy(r => r.Draft.EssayId)
            .Select(g => g.OrderByDescending(r => r.CompletedAt).Select(r => r.Id).First())
            .ToListAsync();

        return await _db.EssayCorrections.AsNoTracking()
            .Where(c => latest.Contains(c.ReviewId) && c.RuleCode != null)
            .Select(c => new Application.Essays.ReviewedCorrectionRow(
                c.Review.Draft.EssayId,
                c.Review.Draft.Essay.Language!,
                c.Review.CompletedAt ?? c.Review.CreatedAt,
                c.Id,
                c.RuleCode!,
                c.Category,
                c.OriginalText,
                c.SuggestedText,
                c.Explanation))
            .ToListAsync();
    }

    public Task SaveChangesAsync() => _db.SaveChangesAsync();

    public void ClearTracked() => _db.ChangeTracker.Clear();
}

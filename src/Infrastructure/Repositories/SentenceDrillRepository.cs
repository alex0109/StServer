using System.Text.Json;
using Application.Essays;
using Application.Interfaces;
using Application.SentenceDrills;
using Domain.Entities;
using Domain.Utility.Essay;
using Domain.Utility.WordExercise;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infrastructure.Repositories;

public class SentenceDrillRepository : ISentenceDrillRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Enough finished drills to cover any recurring window; mistakes older than this never reach the count
    private const int RecurringScan = 60;

    private readonly AppDbContext _db;

    public SentenceDrillRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<SentenceDrillAttempt?> GetAsync(Guid attemptId, Guid userId) =>
        _db.SentenceDrillAttempts.FirstOrDefaultAsync(x => x.Id == attemptId && x.UserId == userId);

    // The id is the client's: two requests at once can't both insert it, the second learns it is taken
    public async Task<bool> TryAddAsync(SentenceDrillAttempt attempt)
    {
        _db.SentenceDrillAttempts.Add(attempt);
        try
        {
            await _db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _db.Entry(attempt).State = EntityState.Detached;
            return false;
        }
    }

    public Task SaveChangesAsync() => _db.SaveChangesAsync();

    public async Task<List<DictionaryEntry>> GetWordCandidatesAsync(Guid userId, string languageCode, DateTime now, int take) =>
        await _db.DictionaryEntries.AsNoTracking()
            .Where(e => e.Dictionary.UserId == userId && e.Dictionary.Language == languageCode)
            // Due studied words first, then any studied word, then the newest added
            .OrderByDescending(e => e.Progress != null && e.Progress.Due <= now)
            .ThenByDescending(e => e.Progress != null)
            .ThenByDescending(e => e.CreatedAt)
            .Take(take)
            .ToListAsync();

    public async Task<List<ReviewedCorrectionRow>> GetReviewedCorrectionsAsync(Guid userId, string? language)
    {
        var done = await _db.SentenceDrillAttempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.Status == WordCheckStatus.Done && a.Feedback != null
                        && (language == null || a.Language == language))
            .OrderByDescending(a => a.CompletedAt)
            .Take(RecurringScan)
            .Select(a => new { a.Id, a.Language, a.CompletedAt, a.CreatedAt, a.Feedback })
            .ToListAsync();

        var rows = new List<ReviewedCorrectionRow>();
        foreach (var attempt in done)
        {
            var feedback = attempt.Feedback!.Deserialize<SentenceDrillFeedback>(Json);
            if (feedback is null) continue;
            var reviewedAt = attempt.CompletedAt ?? attempt.CreatedAt;
            foreach (var correction in feedback.Corrections)
            {
                if (string.IsNullOrEmpty(correction.RuleCode)) continue;
                var category = Enum.TryParse<EssayCorrectionCategory>(correction.Category, out var parsed)
                    ? parsed
                    : EssayCorrectionCategory.Grammar;
                rows.Add(new ReviewedCorrectionRow(attempt.Id, attempt.Language, reviewedAt, correction.Id,
                    correction.RuleCode, category, correction.Original, correction.Correction, correction.Explanation));
            }
        }

        return rows;
    }
}

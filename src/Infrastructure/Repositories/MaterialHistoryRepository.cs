using Application.Interfaces;
using Application.MaterialHistory;
using Domain.Entities;
using Domain.Utility.Note;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class MaterialHistoryRepository : IMaterialHistoryRepository
{
    private readonly AppDbContext _db;

    public MaterialHistoryRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<List<MaterialActivityEvent>> GetUserActivityAsync(Guid userId, DateTime from, DateTime to) =>
        _db.MaterialActivityEvents.AsNoTracking()
            .Where(x => x.UserId == userId && x.OccurredAt >= from && x.OccurredAt < to)
            .OrderBy(x => x.OccurredAt)
            .ToListAsync();

    public Task<List<MaterialActivityEvent>> GetMaterialActivityAsync(Guid userId, Guid materialId) =>
        _db.MaterialActivityEvents.AsNoTracking()
            .Where(x => x.UserId == userId && x.MaterialId == materialId)
            .OrderBy(x => x.OccurredAt)
            .ToListAsync();

    public async Task<List<MasteryItem>> GetMasteryItemsAsync(Guid materialId)
    {
        var questions = await _db.Questions.AsNoTracking()
            .Where(q => q.MaterialId == materialId && q.IsActive && q.DeletedAt == null)
            .Select(q => new MasteryItem(
                q.Id,
                false,
                (int)q.QuestionDifficulty,
                q.CreatedAt,
                q.Progress == null ? null : q.Progress.State,
                q.Progress == null ? null : q.Progress.Stability))
            .ToListAsync();

        var words = await _db.DictionaryEntries.AsNoTracking()
            .Where(e => e.Dictionary.MaterialId == materialId && !e.IsArchived)
            .Select(e => new MasteryItem(
                e.Id,
                true,
                1,
                e.CreatedAt,
                e.Progress == null ? null : e.Progress.State,
                e.Progress == null ? null : e.Progress.Stability))
            .ToListAsync();

        return [..questions, ..words];
    }

    public async Task<List<ItemReview>> GetItemReviewsAsync(Guid materialId)
    {
        var questions = await _db.QuestionReviews.AsNoTracking()
            .Where(r => r.Question.MaterialId == materialId)
            .Select(r => new ItemReview(r.QuestionId, r.Id, r.ReviewedAt, r.Rating, r.PrevState, r.PrevStability))
            .ToListAsync();

        var words = await _db.FlashcardReviews.AsNoTracking()
            .Where(r => r.Entry.Dictionary.MaterialId == materialId)
            .Select(r => new ItemReview(r.EntryId, r.Id, r.ReviewedAt, r.Rating, r.PrevState, r.PrevStability))
            .ToListAsync();

        return [..questions, ..words];
    }

    // Rounded to 15 minutes in SQL, so a backfill of a million events comes back as a few thousand rows
    public async Task<List<TouchedMaterial>> GetTouchedSinceAsync(DateTime since)
    {
        var rows = await _db.Database.SqlQuery<TouchedRow>($"""
            SELECT e."UserId", e."MaterialId",
                   date_bin('15 minutes', e."OccurredAt", TIMESTAMPTZ '2000-01-01 00:00:00+00') AS "At"
            FROM "MaterialActivityEvents" e
            WHERE e."CreatedAt" >= {since}
            UNION
            SELECT t."UserId", a."MaterialId",
                   date_bin('15 minutes', r."AnsweredAt", TIMESTAMPTZ '2000-01-01 00:00:00+00') AS "At"
            FROM "Attempts" t
            JOIN "Assessments" a ON a."Id" = t."AssessmentId"
            JOIN "Results" r ON r."AttemptId" = t."Id"
            WHERE t."FinishedAt" >= {since}
            """).ToListAsync();

        return rows.Select(x => new TouchedMaterial(x.UserId, x.MaterialId, DateTime.SpecifyKind(x.At, DateTimeKind.Utc))).ToList();
    }

    public Task<List<TouchedDay>> GetDaysUpdatedSinceAsync(DateTime since) =>
        _db.MaterialDailyStats.AsNoTracking()
            .Where(x => x.UpdatedAt >= since)
            .Select(x => new TouchedDay(x.UserId, x.MaterialId, x.LocalDate))
            .ToListAsync();

    public async Task SaveDayAsync(Guid userId, Guid materialId, MaterialDay day, DateTime updatedAt)
    {
        if (day.IsEmpty)
        {
            await _db.MaterialDailyStats
                .Where(x => x.UserId == userId && x.MaterialId == materialId && x.LocalDate == day.Date)
                .ExecuteDeleteAsync();
            return;
        }

        // The material may be deleted between reading and writing: then there is nothing to write
        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "MaterialDailyStats"
                ("UserId", "MaterialId", "LocalDate", "Events", "ActiveSeconds", "Sessions", "QuestionsAnswered",
                 "QuestionsCorrect", "CardsReviewed", "CardsRemembered", "WordsAdded", "WordsLearned", "EssaysChecked",
                 "MasteryPercent", "UpdatedAt")
            SELECT {userId}, {materialId}, {day.Date}, {day.Events}, {day.ActiveSeconds}, {day.Sessions},
                   {day.QuestionsAnswered}, {day.QuestionsCorrect}, {day.CardsReviewed}, {day.CardsRemembered},
                   {day.WordsAdded}, {day.WordsLearned}, {day.EssaysChecked}, {day.MasteryPercent}, {updatedAt}
            WHERE EXISTS (SELECT 1 FROM "Materials" m WHERE m."Id" = {materialId})
            ON CONFLICT ("UserId", "MaterialId", "LocalDate") DO UPDATE SET
                "Events" = EXCLUDED."Events",
                "ActiveSeconds" = EXCLUDED."ActiveSeconds",
                "Sessions" = EXCLUDED."Sessions",
                "QuestionsAnswered" = EXCLUDED."QuestionsAnswered",
                "QuestionsCorrect" = EXCLUDED."QuestionsCorrect",
                "CardsReviewed" = EXCLUDED."CardsReviewed",
                "CardsRemembered" = EXCLUDED."CardsRemembered",
                "WordsAdded" = EXCLUDED."WordsAdded",
                "WordsLearned" = EXCLUDED."WordsLearned",
                "EssaysChecked" = EXCLUDED."EssaysChecked",
                "MasteryPercent" = EXCLUDED."MasteryPercent",
                "UpdatedAt" = EXCLUDED."UpdatedAt"
            """);
    }

    public Task<List<MaterialDailyStat>> GetDaysAsync(Guid userId, Guid materialId) =>
        _db.MaterialDailyStats.AsNoTracking()
            .Where(x => x.UserId == userId && x.MaterialId == materialId)
            .OrderBy(x => x.LocalDate)
            .ToListAsync();

    public Task<List<DictionaryEntry>> GetWordsAsync(IReadOnlyCollection<Guid> entryIds) =>
        _db.DictionaryEntries.AsNoTracking()
            .Where(x => entryIds.Contains(x.Id))
            .ToListAsync();

    public Task<List<Note>> GetCheckedEssaysAsync(Guid materialId) =>
        _db.Notes.AsNoTracking()
            .Where(x => x.MaterialId == materialId && x.Type == NoteType.essay && x.EssayReview != null)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();

    public async Task<List<ReviewedEssayRow>> GetReviewedEssaysAsync(Guid materialId)
    {
        var rows = await _db.Essays.AsNoTracking()
            .Where(e => e.MaterialId == materialId)
            .Select(e => new
            {
                e.Id,
                e.LegacyNoteId,
                e.Title,
                e.CreatedAt,
                Text = e.Drafts.OrderByDescending(d => d.VersionNumber).Select(d => d.Text).First(),
                Review = e.Drafts.SelectMany(d => d.Reviews)
                    .Where(r => r.Status == Domain.Utility.Essay.EssayReviewStatus.Completed && r.OverallScore != null)
                    .OrderByDescending(r => r.CompletedAt)
                    .Select(r => new { r.CompletedAt, r.CreatedAt, r.OverallScore, Errors = r.Corrections.Count, r.Format, r.ExamResult })
                    .FirstOrDefault(),
            })
            .Where(x => x.Review != null)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();

        return rows.Select(x => new ReviewedEssayRow(x.Id, x.LegacyNoteId, x.Title, x.CreatedAt,
                x.Review!.CompletedAt ?? x.Review.CreatedAt, x.Review.OverallScore!.Value, x.Review.Errors, x.Review.Format,
                x.Review.ExamResult, x.Text))
            .ToList();
    }

    public sealed class TouchedRow
    {
        public Guid UserId { get; set; }
        public Guid MaterialId { get; set; }
        public DateTime At { get; set; }
    }
}

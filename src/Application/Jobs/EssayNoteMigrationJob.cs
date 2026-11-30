using Application.DTOs.Essay;
using Application.Essays;
using Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Application.Jobs;

// Moves essay notes into the essays section. Runs on start and every night, and can be started by an admin; a
// second run adds nothing. The notes themselves are never changed or deleted: removing them is a later step the
// owner approves. A note edited after the move is copied again while its essay is untouched in the new section.
// Only ids and counts are logged, never text
public class EssayNoteMigrationJob
{
    public const int BatchSize = 500;

    private readonly IEssayRepository _essays;
    private readonly TimeProvider _time;
    private readonly ILogger<EssayNoteMigrationJob> _logger;

    public EssayNoteMigrationJob(IEssayRepository essays, TimeProvider time, ILogger<EssayNoteMigrationJob> logger)
    {
        _essays = essays;
        _time = time;
        _logger = logger;
    }

    public async Task<EssayMigrationReportDto> Run()
    {
        int seen = 0, migrated = 0, refreshed = 0, already = 0, unreadable = 0, withReview = 0, anchored = 0, unanchored = 0;
        Guid? after = null;

        while (true)
        {
            var notes = await _essays.GetEssayNotesAsync(after, BatchSize);
            if (notes.Count == 0) break;

            var existing = await _essays.GetByLegacyNotesAsync(notes.Select(x => x.Id).ToList());
            var languages = await _essays.GetStudyLanguagesAsync(notes.Select(x => x.UserId).Distinct().ToList());
            var now = _time.GetUtcNow().UtcDateTime;

            foreach (var note in notes)
            {
                seen++;
                var language = languages.GetValueOrDefault(note.UserId);

                if (existing.TryGetValue(note.Id, out var essay))
                {
                    if (note.UpdatedAt <= essay.LegacyNoteUpdatedAt || !EssayNoteConverter.CanRefresh(essay))
                    {
                        already++;
                        continue;
                    }

                    var fresh = EssayNoteConverter.Convert(note, language, now);
                    if (fresh is null)
                    {
                        unreadable++;
                        _logger.LogWarning("Essay note {NoteId} has text that can't be read; its essay keeps the earlier copy", note.Id);
                        continue;
                    }

                    var draft = essay.Drafts.Single();
                    _essays.RemoveReviews(draft.Reviews.ToList());
                    draft.Reviews.Clear();
                    EssayNoteConverter.Refresh(essay, fresh.Essay);
                    refreshed++;
                    Count(fresh, ref withReview, ref anchored, ref unanchored);
                    continue;
                }

                var conversion = EssayNoteConverter.Convert(note, language, now);
                if (conversion is null)
                {
                    unreadable++;
                    _logger.LogWarning("Essay note {NoteId} has text that can't be read; it stays a note", note.Id);
                    continue;
                }

                await _essays.AddAsync(conversion.Essay);
                migrated++;
                Count(conversion, ref withReview, ref anchored, ref unanchored);
            }

            await _essays.SaveChangesAsync();
            _essays.ClearTracked();
            after = notes[^1].Id;
        }

        var report = new EssayMigrationReportDto
        {
            NotesSeen = seen,
            Migrated = migrated,
            Refreshed = refreshed,
            AlreadyMigrated = already,
            Unreadable = unreadable,
            WithReview = withReview,
            CorrectionsAnchored = anchored,
            CorrectionsUnanchored = unanchored,
        };

        _logger.LogInformation(
            "Essay notes move: {Seen} seen, {Migrated} moved, {Refreshed} copied again, {Already} already moved, " +
            "{Unreadable} unreadable, {WithReview} with a review, corrections {Anchored} marked / {Unanchored} not found",
            seen, migrated, refreshed, already, unreadable, withReview, anchored, unanchored);

        return report;
    }

    // Every essay note has its essay, with the same text and the same last check. A draft already edited in the
    // new section, or a note edited since the last copy, is not compared
    public async Task<EssayMigrationCheckDto> Check()
    {
        int notesCount = 0, withEssay = 0, textMismatches = 0, reviewMismatches = 0;
        var missing = new List<Guid>();
        var mismatched = new List<Guid>();
        Guid? after = null;
        var now = _time.GetUtcNow().UtcDateTime;

        while (true)
        {
            var notes = await _essays.GetEssayNotesAsync(after, BatchSize);
            if (notes.Count == 0) break;

            var essays = await _essays.GetByLegacyNotesAsync(notes.Select(x => x.Id).ToList());

            foreach (var note in notes)
            {
                notesCount++;
                if (!essays.TryGetValue(note.Id, out var essay))
                {
                    missing.Add(note.Id);
                    continue;
                }

                withEssay++;
                if (!EssayNoteConverter.CanRefresh(essay) || note.UpdatedAt > essay.LegacyNoteUpdatedAt) continue;

                var expected = EssayNoteConverter.Convert(note, null, now);
                var draft = essay.Drafts.Single();
                var textDiffers = expected is null
                                  || !string.Equals(
                                      draft.Text.Normalize(System.Text.NormalizationForm.FormC),
                                      expected.Essay.Drafts.Single().Text.Normalize(System.Text.NormalizationForm.FormC),
                                      StringComparison.Ordinal)
                                  || draft.WordCount != expected.Essay.Drafts.Single().WordCount;

                var legacy = EssayRules.FromDocument(note.EssayReview);
                var review = draft.Reviews.SingleOrDefault();
                var reviewDiffers = legacy is null
                    ? review is not null
                    : review is null || review.OverallScore != legacy.Score || review.Corrections.Count != legacy.Corrections.Count;

                if (textDiffers) textMismatches++;
                if (reviewDiffers) reviewMismatches++;
                if (textDiffers || reviewDiffers) mismatched.Add(note.Id);
            }

            _essays.ClearTracked();
            after = notes[^1].Id;
        }

        return new EssayMigrationCheckDto
        {
            EssayNotes = notesCount,
            WithEssay = withEssay,
            Missing = missing.Count,
            TextMismatches = textMismatches,
            ReviewMismatches = reviewMismatches,
            MissingNoteIds = missing.Take(100).ToList(),
            MismatchedNoteIds = mismatched.Take(100).ToList(),
        };
    }

    private static void Count(NoteConversion conversion, ref int withReview, ref int anchored, ref int unanchored)
    {
        if (conversion.HasReview) withReview++;
        anchored += conversion.Anchored;
        unanchored += conversion.Unanchored;
    }
}

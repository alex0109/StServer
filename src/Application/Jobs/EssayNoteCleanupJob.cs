using System.Text;
using Application.DTOs.Essay;
using Application.Essays;
using Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Application.Jobs;

// Deletes essay notes whose essay is verified, never anything else. It first runs the move once more, so notes
// written or edited since are copied, then checks each note against its essay:
// - an essay exists for it, and the note was not edited after its last copy;
// - the essay was already written on in the essays section (the user's copy now), or its text, word count and last
//   check are the same as the note's.
// Notes that fail stay, with their ids in the report. Questions made from a deleted note stay in the material.
// Run only when the owner asks: deleting can't be undone. Only ids and counts are logged
public class EssayNoteCleanupJob
{
    private readonly IEssayRepository _essays;
    private readonly EssayNoteMigrationJob _move;
    private readonly TimeProvider _time;
    private readonly ILogger<EssayNoteCleanupJob> _logger;

    public EssayNoteCleanupJob(IEssayRepository essays, EssayNoteMigrationJob move, TimeProvider time, ILogger<EssayNoteCleanupJob> logger)
    {
        _essays = essays;
        _move = move;
        _time = time;
        _logger = logger;
    }

    public async Task<EssayNoteCleanupReportDto> Run()
    {
        await _move.Run();

        int seen = 0, deleted = 0, noEssay = 0, changed = 0, mismatch = 0;
        var kept = new List<Guid>();
        Guid? after = null;
        var now = _time.GetUtcNow().UtcDateTime;

        while (true)
        {
            var notes = await _essays.GetEssayNotesAsync(after, EssayNoteMigrationJob.BatchSize);
            if (notes.Count == 0) break;
            after = notes[^1].Id;

            var essays = await _essays.GetByLegacyNotesAsync(notes.Select(x => x.Id).ToList());
            var verified = new List<Guid>();

            foreach (var note in notes)
            {
                seen++;
                if (!essays.TryGetValue(note.Id, out var essay))
                {
                    noEssay++;
                    kept.Add(note.Id);
                    continue;
                }

                if (note.UpdatedAt > essay.LegacyNoteUpdatedAt)
                {
                    changed++;
                    kept.Add(note.Id);
                    continue;
                }

                // Written on in the essays section: that essay is the user's text now
                if (!EssayNoteConverter.CanRefresh(essay) || Matches(note, essay, now))
                {
                    verified.Add(note.Id);
                    continue;
                }

                mismatch++;
                kept.Add(note.Id);
            }

            _essays.ClearTracked();
            if (verified.Count > 0) deleted += await _essays.DeleteEssayNotesAsync(verified);
        }

        _logger.LogWarning(
            "Moved essay notes deleted: {Deleted} of {Seen}; kept {NoEssay} without an essay, {Changed} changed since the move, {Mismatch} not matching",
            deleted, seen, noEssay, changed, mismatch);

        return new EssayNoteCleanupReportDto
        {
            Checked = seen,
            Deleted = deleted,
            Kept = kept.Count,
            KeptWithoutEssay = noEssay,
            KeptChangedSinceMove = changed,
            KeptNotMatching = mismatch,
            KeptNoteIds = kept.Take(100).ToList(),
        };
    }

    // The same text, word count and last check as a fresh copy of the note would have
    private static bool Matches(EssayNoteRow note, Domain.Entities.Essay essay, DateTime now)
    {
        var expected = EssayNoteConverter.Convert(note, null, now);
        if (expected is null) return false;

        var draft = essay.Drafts.Single();
        var copy = expected.Essay.Drafts.Single();
        if (!string.Equals(draft.Text.Normalize(NormalizationForm.FormC), copy.Text.Normalize(NormalizationForm.FormC), StringComparison.Ordinal)
            || draft.WordCount != copy.WordCount)
            return false;

        var legacy = EssayRules.FromDocument(note.EssayReview);
        var review = draft.Reviews.SingleOrDefault();
        return legacy is null
            ? review is null
            : review is not null && review.OverallScore == legacy.Score && review.Corrections.Count == legacy.Corrections.Count;
    }
}

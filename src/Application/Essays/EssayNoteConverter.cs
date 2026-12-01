using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Essay;
using ReviewEntity = Domain.Entities.EssayReview;
using CorrectionEntity = Domain.Entities.EssayCorrection;
using LegacyReview = Application.Essays.EssayReview;

namespace Application.Essays;

// What making an essay from a note came to, for the counts of the move
public sealed record NoteConversion(Essay Essay, bool HasReview, int Anchored, int Unanchored);

// Turns an essay note into an essay: the same title, task, exam format and text, the last check as a review.
// Every character of the text is kept; formatting (bold, lists) becomes plain text, the note keeps the original
public static class EssayNoteConverter
{
    public const string LegacyPromptVersion = "legacy";

    // Null when the note's stored text can't be read: nothing is made, so nothing is lost
    public static NoteConversion? Convert(EssayNoteRow note, string? studyLanguage, DateTime now)
    {
        var text = EssayText.FromNote(note.TextContent);
        if (text is null) return null;

        var format = EssayFormat.FromCode(note.EssayFormat);
        var facts = format?.Facts;
        var essayId = Guid.NewGuid();
        var wordCount = EssayRules.CountWords(text);
        var legacy = EssayRules.FromDocument(note.EssayReview);

        var draft = new EssayDraft
        {
            Id = Guid.NewGuid(),
            EssayId = essayId,
            VersionNumber = 1,
            Text = text,
            WordCount = wordCount,
            Version = 1,
            CreatedAt = note.CreatedAt,
            UpdatedAt = note.UpdatedAt,
        };

        var essay = new Essay
        {
            Id = essayId,
            UserId = note.UserId,
            MaterialId = note.MaterialId,
            Title = string.IsNullOrWhiteSpace(note.Title) ? "Essay" : note.Title,
            Language = format?.Language ?? EssayLanguages.FromName(studyLanguage),
            Level = format?.Level,
            TaskType = TaskTypeOf(format),
            Format = format?.Code,
            Task = EssayRules.NormalizeTask(note.EssayTask),
            MinWords = facts?.MinWords,
            TimeLimitMinutes = facts?.Minutes,
            Status = legacy is null ? EssayStatus.Draft : EssayStatus.Reviewed,
            LegacyNoteId = note.Id,
            LegacyNoteUpdatedAt = note.UpdatedAt,
            CreatedAt = note.CreatedAt,
            UpdatedAt = note.UpdatedAt,
            Drafts = { draft },
        };

        if (legacy is null) return new NoteConversion(essay, false, 0, 0);

        // The check was of this text: the draft counts as submitted, a new one is written after it
        draft.SubmittedAt = legacy.CheckedAt;
        draft.TextHash = EssayText.Hash(text);
        var (review, anchored, unanchored) = Review(legacy, draft, note.UserId, wordCount);
        draft.Reviews.Add(review);

        return new NoteConversion(essay, true, anchored, unanchored);
    }

    // An essay note copied with a material (share link or library) has no check: only the text moves, straight into
    // the essays section of the copy; there is no note to point back to
    public static Essay? FromCopiedNote(Note note, string? studyLanguage, DateTime now)
    {
        var essay = Convert(new EssayNoteRow(note.Id, note.UserId, note.MaterialId, note.Title, note.TextContent, note.EssayTask,
            note.EssayFormat, null, now, now), studyLanguage, now)?.Essay;
        if (essay is null) return null;
        essay.LegacyNoteId = null;
        essay.LegacyNoteUpdatedAt = null;
        return essay;
    }

    // An essay of a shared material for another user: the task and the latest text, as a new draft; reviews,
    // drafts before it and everything learned from it stay with the owner
    public static Essay CopyEssay(Essay source, Guid userId, Guid materialId, DateTime now)
    {
        var text = source.Drafts.OrderBy(x => x.VersionNumber).LastOrDefault()?.Text ?? "";
        var id = Guid.NewGuid();
        return new Essay
        {
            Id = id,
            UserId = userId,
            MaterialId = materialId,
            Title = source.Title,
            Language = source.Language,
            Level = source.Level,
            TaskType = source.TaskType,
            Format = source.Format,
            Task = source.Task,
            PromptId = source.PromptId,
            MinWords = source.MinWords,
            MaxWords = source.MaxWords,
            TimeLimitMinutes = source.TimeLimitMinutes,
            Status = EssayStatus.Draft,
            CreatedAt = now,
            UpdatedAt = now,
            Drafts =
            {
                new EssayDraft
                {
                    Id = Guid.NewGuid(), EssayId = id, VersionNumber = 1, Text = text, WordCount = EssayRules.CountWords(text),
                    Version = 1, CreatedAt = now, UpdatedAt = now,
                },
            },
        };
    }

    // An essay's text in the editor's document shape, one paragraph per line: how the library keeps essays
    public static Application.DTOs.RichTextDocument.RichTextDocument ToDocument(string text) => new()
    {
        Type = "doc",
        Content = EssayText.Normalize(text).Split('\n')
            .Select(line => new Application.DTOs.RichTextDocument.Node
            {
                Type = "paragraph",
                Content = line.Length == 0 ? null : [new Application.DTOs.RichTextDocument.Node { Type = "text", Text = line }],
            })
            .ToList(),
    };

    // Copies a note edited after the move onto its essay, as long as nobody touched the essay in the new section
    public static bool CanRefresh(Essay essay) =>
        essay.Drafts.Count == 1
        && essay.Drafts.All(d => d.Version == 1)
        && essay.Drafts.SelectMany(d => d.Reviews).All(r => r.IsLegacy);

    public static void Refresh(Essay essay, Essay fresh)
    {
        var draft = essay.Drafts.Single();
        var source = fresh.Drafts.Single();

        essay.Title = fresh.Title;
        essay.Language = fresh.Language ?? essay.Language;
        essay.Level = fresh.Level;
        essay.TaskType = fresh.TaskType;
        essay.Format = fresh.Format;
        essay.Task = fresh.Task;
        essay.MinWords = fresh.MinWords;
        essay.TimeLimitMinutes = fresh.TimeLimitMinutes;
        essay.Status = fresh.Status;
        essay.LegacyNoteUpdatedAt = fresh.LegacyNoteUpdatedAt;
        essay.UpdatedAt = fresh.UpdatedAt;

        draft.Text = source.Text;
        draft.WordCount = source.WordCount;
        draft.SubmittedAt = source.SubmittedAt;
        draft.TextHash = source.TextHash;
        draft.UpdatedAt = source.UpdatedAt;

        foreach (var review in source.Reviews)
        {
            review.DraftId = draft.Id;
            draft.Reviews.Add(review);
        }
    }

    private static EssayTaskType TaskTypeOf(EssayFormat? format) => format switch
    {
        null => EssayTaskType.Other,
        { Kind: EssayKind.Essay } => EssayTaskType.Essay,
        { Exam: EssayExam.Dtb } => EssayTaskType.FormalLetter,
        _ => EssayTaskType.Other,
    };

    private static (ReviewEntity Review, int Anchored, int Unanchored) Review(LegacyReview legacy, EssayDraft draft, Guid userId, int wordCount)
    {
        var review = new ReviewEntity
        {
            Id = Guid.NewGuid(),
            DraftId = draft.Id,
            UserId = userId,
            Status = EssayReviewStatus.Completed,
            Format = legacy.Format,
            FeedbackLanguage = legacy.Language,
            Criteria = EssayJson.ToDocument(legacy.Criteria),
            OverallScore = legacy.Score,
            ExamResult = legacy.ExamResult,
            Strengths = EssayJson.ToDocument(legacy.Strengths),
            Improvements = EssayJson.ToDocument(legacy.Improvements),
            IsTextTruncated = legacy.IsTextTruncated,
            PromptVersion = LegacyPromptVersion,
            IsLegacy = true,
            // The note kept only its last check; a different word count means the text changed after it
            IsOutdated = legacy.WordCount != wordCount,
            CreatedAt = legacy.CheckedAt,
            CompletedAt = legacy.CheckedAt,
        };

        // Old checks gave no positions: each fragment is looked for in the text, in reading order
        var anchors = CorrectionAnchoring.Locate(draft.Text,
            legacy.Corrections.Select(x => new AnchorRequest(x.Original)).ToList());
        var kept = CorrectionAnchoring.KeepNonOverlapping(
            anchors.Select(a => (a, EssayCorrectionSeverity.Minor)).ToList());

        var anchored = 0;
        for (var i = 0; i < legacy.Corrections.Count; i++)
        {
            var correction = legacy.Corrections[i];
            // A fragment not found, or overlapping one already marked, stays in the list without a mark
            var anchor = kept.Contains(i) ? anchors[i] : null;
            if (anchor is not null) anchored++;

            review.Corrections.Add(new CorrectionEntity
            {
                Id = Guid.NewGuid(),
                ReviewId = review.Id,
                Position = i,
                StartOffset = anchor?.Start,
                EndOffset = anchor?.End,
                OriginalText = Limit(correction.Original, CorrectionEntity.MaxFragmentLength),
                SuggestedText = Limit(correction.Correction, CorrectionEntity.MaxFragmentLength),
                Explanation = Limit(correction.Explanation, CorrectionEntity.MaxExplanationLength),
                Category = correction.Category,
                Severity = EssayCorrectionSeverity.Minor,
            });
        }

        return (review, anchored, legacy.Corrections.Count - anchored);
    }

    private static string Limit(string value, int max) => value.Length <= max ? value : value[..max];
}

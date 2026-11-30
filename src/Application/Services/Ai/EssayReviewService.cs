using Application.MaterialHistory;
using Application.Ai.Prompts;
using Application.Ai.Text;
using Application.DTOs.Ai;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Mappers;
using Application.Profile;
using Domain.Utility.Note;

namespace Application.Services.Ai;

public class EssayReviewService : IEssayReviewService
{
    private readonly INoteRepository _notes;
    private readonly IAiService _ai;
    private readonly IUserContext _user;
    private readonly TimeProvider _time;
    private readonly IUserProfileService? _profiles;
    private readonly IMaterialActivityRecorder? _activity;
    private readonly EssaysOptions? _essays;

    public EssayReviewService(
        INoteRepository notes,
        IAiService ai,
        IUserContext user,
        TimeProvider? time = null,
        IUserProfileService? profiles = null,
        IMaterialActivityRecorder? activity = null,
        EssaysOptions? essays = null)
    {
        _essays = essays;
        _notes = notes;
        _ai = ai;
        _user = user;
        _time = time ?? TimeProvider.System;
        _profiles = profiles;
        _activity = activity;
    }

    public async Task<EssayReviewResponseDto?> ReviewAsync(
        Guid materialId,
        Guid noteId,
        CancellationToken cancellationToken = default)
    {
        var note = await _notes.GetByIdAsync(noteId, materialId, _user.UserId);
        if (note is null) return null;

        if (note.Type != NoteType.essay)
            throw new BadRequestException("Only an essay can be checked");

        // With the essays section on, essays are checked there
        if (_essays?.IsOnFor(_user.UserId) == true)
            throw new BadRequestException("Essays are checked in the essays section now");

        // Checked before the AI is asked, so a too short text costs nothing from the quota
        var text = RichTextConverter.ToPlainText(note.TextContent);
        var wordCount = EssayRules.CountWords(text);
        if (wordCount < EssayRules.MinWords)
            throw new BadRequestException($"The essay is too short to check, write at least {EssayRules.MinWords} words");

        // Feedback in the language chosen for explanations or the site language, never only in the essay's own
        var language = _profiles is null
            ? ProfileLanguages.QuestionLanguage
            : await _profiles.GetEssayFeedbackLanguageAsync(_user.UserId);

        // An essay written for an exam is checked by that exam's rules; the rest by the general check
        var format = EssayFormat.FromCode(note.EssayFormat);
        var promptLanguage = ProfileLanguages.PromptName(language);
        EssayReviewDraft draft;
        bool isTruncated;
        if (format is null)
        {
            var prompt = new EssayReviewPrompt(text, note.EssayTask, promptLanguage);
            draft = (await _ai.RunAsync(prompt, cancellationToken)).Value;
            isTruncated = prompt.IsTextTruncated;
        }
        else
        {
            var prompt = new ExamEssayReviewPrompt(text, note.EssayTask, format, promptLanguage);
            draft = (await _ai.RunAsync(prompt, cancellationToken)).Value;
            isTruncated = prompt.IsTextTruncated;
        }

        var review = new EssayReview
        {
            Score = EssayRules.Overall(draft.Criteria),
            Criteria = draft.Criteria.ToList(),
            Strengths = draft.Strengths.ToList(),
            Improvements = draft.Improvements.ToList(),
            Corrections = draft.Corrections.ToList(),
            WordCount = wordCount,
            Language = language,
            IsTextTruncated = isTruncated,
            CheckedAt = _time.GetUtcNow().UtcDateTime,
            Format = format?.Code,
            ExamResult = draft.ExamResult,
        };

        // The text is not changed, so the note keeps its UpdatedAt
        note.EssayReview = EssayRules.ToDocument(review);
        // Keyed by the check time as stored, so rebuilding the log from notes finds the same event
        var checkedAt = note.EssayReview.RootElement.GetProperty("checkedAt").GetString()!;
        _activity?.Record(MaterialActivities.EssayChecked(
            note, checkedAt, review.CheckedAt, review.Score, review.WordCount, review.Corrections.Count, review.Format));
        await _notes.SaveChangesAsync();

        return new EssayReviewResponseDto { Note = NoteMapper.ToDto(note) };
    }
}

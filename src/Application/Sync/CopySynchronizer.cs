using System.Text.Json;
using Application.DTOs.RichTextDocument;
using Application.Library;
using Application.Mappers;
using Domain.Entities;
using Domain.Utility.Question;

namespace Application.Sync;

// A locked copy with everything an update may touch, tracked: notes, dictionaries with words and their progress,
// every question (deleted ones too, their note links may need clearing) with options and progress, podcast, subtitles
public record CopyForSync(Material Material, MaterialPodcast? Podcast, MaterialVideo? Video);

public class CopySyncResult
{
    public int Updated { get; set; }
    public int Added { get; set; }
    public int Removed { get; set; }
    // Removed from the source but holding the learner's own rows: kept as theirs
    public int Detached { get; set; }
    public int ProgressReset { get; set; }

    // Rows made by the update. Their ids are set here (questions point at new words), so the database context must
    // be told they are new: found only through a navigation, a row with a key would be taken for an existing one
    public List<object> NewRows { get; } = [];

    public bool Changed => Updated + Added + Removed + Detached > 0;
}

// Brings a locked copy to the source's version. Rows are matched by source key: one in both is updated in place (its
// id, so its progress and history, stay), one only in the source is added, one only in the copy is removed. Rows
// without a key are the learner's own and are never touched, nor are the personal fields (status, deadline,
// subjects, archived words). Progress is reset only when the right answer changes. Nothing is recorded as the
// learner's activity
public static class CopySynchronizer
{
    public static CopySyncResult Apply(CopyForSync copy, SyncContent content, DateTime now)
    {
        var material = copy.Material;
        var result = new CopySyncResult();
        var textChanged = false;

        // The material itself
        var linkChanged = material.Link != content.Link;
        var materialChanged = Set(material.Title, content.Title, x => material.Title = x)
                              | Set(material.Type, content.Type, x => material.Type = x)
                              | Set(material.Link, content.Link, x => material.Link = x);
        if (SetJson(material.Content, Stored(content.Content), x => material.Content = x))
        {
            materialChanged = true;
            textChanged = true;
        }
        if (materialChanged) result.Updated++;

        var questions = material.Questions.ToList();

        SyncDictionaries(material, content, questions, now, result);
        textChanged |= SyncNotes(material, content, questions, now, result);
        SyncQuestions(material, content, questions, now, result);

        // What was made from the old content is marked, the learner decides whether to make it again
        if (textChanged && copy.Podcast is { StaleAt: null } podcast) podcast.StaleAt = now;
        if (linkChanged && copy.Video is { StaleAt: null } video) video.StaleAt = now;

        material.SyncedVersion = content.Version;
        material.SyncedAt = now;
        if (result.Changed) material.UpdatedAt = now;

        return result;
    }

    // Folded the same way for the old and the new version: letter case, spacing and Unicode forms don't count
    internal static string CorrectAnswer(QuestionType type, string? answer, IEnumerable<(string Name, bool IsCorrect)> options) =>
        type is QuestionType.Options or QuestionType.TrueFalse
            ? $"{type}|{string.Join('\u001F', options.Where(x => x.IsCorrect).Select(x => Fold(x.Name)).Order(StringComparer.Ordinal))}"
            : $"{type}|{Fold(answer)}";

    internal static string WordAnswer(string term, string translation) => $"{Fold(term)}\u001F{Fold(translation)}";

    private static string Fold(string? value) => LibrarySnapshotKeys.Text(value).ToLowerInvariant();

    private static void SyncDictionaries(Material material, SyncContent content, List<Question> questions, DateTime now,
        CopySyncResult result)
    {
        var dictionaries = material.Dictionaries.Where(x => x.SourceKey is not null).ToDictionary(x => x.SourceKey!.Value);
        var entries = material.Dictionaries
            .SelectMany(x => x.Entries)
            .Where(x => x.SourceKey is not null)
            .ToDictionary(x => x.SourceKey!.Value);
        var index = 0;

        foreach (var source in content.Dictionaries)
        {
            if (!dictionaries.TryGetValue(source.Key, out var dictionary))
            {
                dictionary = new Dictionary
                {
                    Id = Guid.NewGuid(),
                    UserId = material.UserId,
                    MaterialId = material.Id,
                    Title = source.Title,
                    Description = source.Description,
                    SourceKey = source.Key,
                    CreatedAt = now.AddMilliseconds(++index),
                    UpdatedAt = now,
                };
                material.Dictionaries.Add(dictionary);
                dictionaries[source.Key] = dictionary;
                result.NewRows.Add(dictionary);
                result.Added++;
            }
            else if (Set(dictionary.Title, source.Title, x => dictionary.Title = x)
                     | Set(dictionary.Description, source.Description, x => dictionary.Description = x))
            {
                dictionary.UpdatedAt = now;
                result.Updated++;
            }

            foreach (var word in source.Entries)
            {
                if (!entries.TryGetValue(word.Key, out var entry))
                {
                    entry = new DictionaryEntry
                    {
                        Id = Guid.NewGuid(),
                        DictionaryId = dictionary.Id,
                        Term = word.Term,
                        Translation = word.Translation,
                        SourceKey = word.Key,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };
                    ApplyWord(entry, word);
                    dictionary.Entries.Add(entry);
                    entries[word.Key] = entry;
                    result.NewRows.Add(entry);
                    result.Added++;
                    continue;
                }

                var answerBefore = WordAnswer(entry.Term, entry.Translation);
                var changed = ApplyWord(entry, word);

                // A word may move to another dictionary of the source and stay the same word, with its progress.
                // Moved between the collections in one go, so it is re-parented and never taken for an orphan
                if (entry.DictionaryId != dictionary.Id)
                {
                    OwnerOf(material, entry).Entries.Remove(entry);
                    dictionary.Entries.Add(entry);
                    entry.DictionaryId = dictionary.Id;
                    entry.Dictionary = dictionary;
                    changed = true;
                }

                if (!changed) continue;

                entry.UpdatedAt = now;
                result.Updated++;
                if (answerBefore != WordAnswer(entry.Term, entry.Translation) && entry.Progress is not null)
                {
                    entry.Progress = null;
                    result.ProgressReset++;
                }
            }
        }

        // Words the source no longer has go, with their progress. A question's link to its word cascades, so every
        // question that pointed at one is unlinked first: the learner's own stay, the source's flashcard question is
        // then removed softly with its history like any other question
        var kept = content.Dictionaries.SelectMany(x => x.Entries).Select(x => x.Key).ToHashSet();
        foreach (var entry in entries.Values.Where(x => !kept.Contains(x.SourceKey!.Value)).ToList())
        {
            foreach (var question in questions.Where(x => x.DictionaryEntryId == entry.Id))
                question.DictionaryEntryId = null;

            OwnerOf(material, entry).Entries.Remove(entry);
            result.Removed++;
        }

        var keptDictionaries = content.Dictionaries.Select(x => x.Key).ToHashSet();
        foreach (var dictionary in dictionaries.Values.Where(x => !keptDictionaries.Contains(x.SourceKey!.Value)).ToList())
        {
            // The learner's own words keep their dictionary, now theirs as well
            if (dictionary.Entries.Any(x => x.SourceKey is null))
            {
                dictionary.SourceKey = null;
                dictionary.UpdatedAt = now;
                result.Detached++;
                continue;
            }

            material.Dictionaries.Remove(dictionary);
            result.Removed++;
        }
    }

    private static Dictionary OwnerOf(Material material, DictionaryEntry entry) =>
        material.Dictionaries.First(x => x.Entries.Contains(entry));

    private static bool ApplyWord(DictionaryEntry entry, SyncEntry word) =>
        Set(entry.Term, word.Term, x => entry.Term = x)
        | Set(entry.Translation, word.Translation, x => entry.Translation = x)
        | Set(entry.Transcription, word.Transcription, x => entry.Transcription = x)
        | Set(entry.PartOfSpeech, word.PartOfSpeech, x => entry.PartOfSpeech = x)
        | Set(entry.Article, DictionaryMapper.ArticleOf(word.PartOfSpeech, word.Article), x => entry.Article = x)
        | Set(entry.GrammarInfo, word.GrammarInfo, x => entry.GrammarInfo = x)
        | Set(entry.Example, word.Example, x => entry.Example = x)
        | Set(entry.ExampleTranslation, word.ExampleTranslation, x => entry.ExampleTranslation = x)
        | Set(entry.Note, word.Note, x => entry.Note = x)
        | Set(entry.Position, word.Position, x => entry.Position = x)
        | SetList(entry.Synonyms, word.Synonyms, x => entry.Synonyms = x);

    // Returns whether the text of the notes changed
    private static bool SyncNotes(Material material, SyncContent content, List<Question> questions, DateTime now,
        CopySyncResult result)
    {
        var notes = material.Notes.Where(x => x.SourceKey is not null).ToDictionary(x => x.SourceKey!.Value);
        var textChanged = false;

        foreach (var source in content.Notes)
        {
            if (!notes.TryGetValue(source.Key, out var note))
            {
                note = new Note
                {
                    Id = Guid.NewGuid(),
                    UserId = material.UserId,
                    MaterialId = material.Id,
                    Title = source.Title,
                    Type = source.Type,
                    TextContent = Stored(source.TextContent),
                    DrawingContent = Document(source.DrawingContent),
                    Order = source.Order,
                    SourceKey = source.Key,
                    CreatedAt = now.AddMilliseconds(source.Order),
                    UpdatedAt = now,
                };
                material.Notes.Add(note);
                result.NewRows.Add(note);
                result.Added++;
                textChanged = true;
                continue;
            }

            var text = SetJson(note.TextContent, Stored(source.TextContent), x => note.TextContent = x);
            var changed = Set(note.Title, source.Title, x => note.Title = x)
                          | Set(note.Type, source.Type, x => note.Type = x)
                          | Set(note.Order, source.Order, x => note.Order = x)
                          | SetJson(note.DrawingContent, Document(source.DrawingContent), x => note.DrawingContent = x)
                          | text;
            if (!changed) continue;

            note.UpdatedAt = now;
            result.Updated++;
            textChanged |= text;
        }

        var kept = content.Notes.Select(x => x.Key).ToHashSet();
        foreach (var note in notes.Values.Where(x => !kept.Contains(x.SourceKey!.Value)).ToList())
        {
            var linked = questions.Where(x => x.NoteId == note.Id).ToList();

            // Questions the learner made from it keep it, as their own note
            if (linked.Any(x => x.SourceKey is null && x.DeletedAt is null))
            {
                note.SourceKey = null;
                note.UpdatedAt = now;
                result.Detached++;
                continue;
            }

            // A question's link to its note cascades, so the rest are unlinked first and keep their history
            foreach (var question in linked) question.NoteId = null;
            material.Notes.Remove(note);
            result.Removed++;
            textChanged = true;
        }

        return textChanged;
    }

    private static void SyncQuestions(Material material, SyncContent content, List<Question> questions, DateTime now,
        CopySyncResult result)
    {
        var live = questions.Where(x => x.SourceKey is not null && x.DeletedAt is null).ToDictionary(x => x.SourceKey!.Value);
        var noteIds = material.Notes.Where(x => x.SourceKey is not null).ToDictionary(x => x.SourceKey!.Value, x => x.Id);
        var entryIds = material.Dictionaries
            .SelectMany(x => x.Entries)
            .Where(x => x.SourceKey is not null)
            .ToDictionary(x => x.SourceKey!.Value, x => x.Id);
        var index = 0;

        // Gone first: a question that leaves frees its word for a new one, and a word has one question
        var kept = content.Questions.Select(x => x.Key).ToHashSet();
        foreach (var question in live.Values.Where(x => !kept.Contains(x.SourceKey!.Value)))
        {
            // Soft, like a learner's delete: answers and reviews stay in the history
            question.IsActive = false;
            question.DeletedAt = now;
            question.DictionaryEntryId = null;
            question.UpdatedAt = now;
            result.Removed++;
        }

        foreach (var source in content.Questions)
        {
            var noteId = source.NoteKey is Guid noteKey && noteIds.TryGetValue(noteKey, out var n) ? n : (Guid?)null;
            var entryId = source.EntryKey is Guid entryKey && entryIds.TryGetValue(entryKey, out var e) ? e : (Guid?)null;

            if (!live.TryGetValue(source.Key, out var question))
            {
                var id = Guid.NewGuid();
                var created = new Question
                {
                    Id = id,
                    UserId = material.UserId,
                    MaterialId = material.Id,
                    NoteId = noteId,
                    DictionaryEntryId = entryId,
                    Title = source.Title,
                    Answer = source.Answer,
                    QuestionType = source.QuestionType,
                    QuestionDifficulty = source.QuestionDifficulty,
                    Explanation = source.Explanation,
                    VideoSeconds = source.VideoSeconds,
                    SourceKey = source.Key,
                    Version = 1,
                    IsActive = true,
                    CreatedAt = now.AddMilliseconds(++index),
                    UpdatedAt = now,
                    Options = source.Options
                        .Select(x => new Option
                        {
                            Id = Guid.NewGuid(), QuestionId = id, Name = x.Name, Position = x.Position, IsCorrect = x.IsCorrect,
                            SourceKey = x.Key,
                        })
                        .ToList(),
                };
                material.Questions.Add(created);
                result.NewRows.Add(created);
                result.Added++;
                continue;
            }

            var answerBefore = CorrectAnswer(question.QuestionType, question.Answer,
                question.Options.Select(x => (x.Name, x.IsCorrect)));

            var changed = Set(question.Title, source.Title, x => question.Title = x)
                          | Set(question.Answer, source.Answer, x => question.Answer = x)
                          | Set(question.QuestionType, source.QuestionType, x => question.QuestionType = x)
                          | Set(question.QuestionDifficulty, source.QuestionDifficulty, x => question.QuestionDifficulty = x)
                          | Set(question.Explanation, source.Explanation, x => question.Explanation = x)
                          | Set(question.VideoSeconds, source.VideoSeconds, x => question.VideoSeconds = x)
                          | Set(question.NoteId, noteId, x => question.NoteId = x)
                          | Set(question.DictionaryEntryId, entryId, x => question.DictionaryEntryId = x)
                          | SyncOptions(question, source, result);
            if (!changed) continue;

            question.UpdatedAt = now;
            result.Updated++;

            var answerAfter = CorrectAnswer(question.QuestionType, question.Answer,
                question.Options.Select(x => (x.Name, x.IsCorrect)));
            if (answerBefore == answerAfter) continue;

            // A new right answer is a new card: the old schedule would quiz the learner on what is no longer true
            question.Version++;
            if (question.Progress is not null)
            {
                question.Progress = null;
                result.ProgressReset++;
            }
        }
    }

    private static bool SyncOptions(Question question, SyncQuestion source, CopySyncResult result)
    {
        var options = question.Options.Where(x => x.SourceKey is not null).ToDictionary(x => x.SourceKey!.Value);
        var changed = false;

        foreach (var item in source.Options)
        {
            if (!options.TryGetValue(item.Key, out var option))
            {
                option = new Option
                {
                    Id = Guid.NewGuid(), QuestionId = question.Id, Name = item.Name, Position = item.Position,
                    IsCorrect = item.IsCorrect, SourceKey = item.Key,
                };
                question.Options.Add(option);
                result.NewRows.Add(option);
                changed = true;
                continue;
            }

            changed |= Set(option.Name, item.Name, x => option.Name = x)
                       | Set(option.Position, item.Position, x => option.Position = x)
                       | Set(option.IsCorrect, item.IsCorrect, x => option.IsCorrect = x);
        }

        var kept = source.Options.Select(x => x.Key).ToHashSet();
        foreach (var option in options.Values.Where(x => !kept.Contains(x.SourceKey!.Value)).ToList())
        {
            question.Options.Remove(option);
            changed = true;
        }

        return changed;
    }

    private static bool Set<T>(T current, T next, Action<T> set)
    {
        if (EqualityComparer<T>.Default.Equals(current, next)) return false;
        set(next);
        return true;
    }

    private static bool SetList(List<string> current, IReadOnlyList<string> next, Action<List<string>> set)
    {
        if (current.SequenceEqual(next)) return false;
        set([..next]);
        return true;
    }

    private static bool SetJson(JsonDocument? current, JsonDocument? next, Action<JsonDocument?> set)
    {
        var same = current is null || next is null
            ? current is null && next is null
            : JsonElement.DeepEquals(current.RootElement, next.RootElement);
        if (same)
        {
            next?.Dispose();
            return false;
        }

        set(next);
        return true;
    }

    // Stored like every other text, so the copy reads it as its own
    private static JsonDocument? Stored(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Object } value ? RichTextJson.ToStored(value) : null;

    private static JsonDocument? Document(JsonElement? element) =>
        element is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } value
            ? JsonDocument.Parse(value.GetRawText())
            : null;
}

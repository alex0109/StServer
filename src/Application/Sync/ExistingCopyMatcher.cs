using System.Globalization;
using System.Text;
using System.Text.Json;
using Application.DTOs.RichTextDocument;
using Application.Library;
using Application.Mappers;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Note;

namespace Application.Sync;

public enum CopyMatchStatus
{
    // Every element of the source is in the copy exactly once, unchanged: it can follow the source
    Lockable,
    // Something of the source was changed or removed in the copy, or the copy is of an older version: it stays as is
    Modified,
    // An element could be one of several rows: never guessed, left for a person to decide
    Ambiguous,
}

public class CopyMatch
{
    public CopyMatchStatus Status { get; init; }
    public List<string> Reasons { get; } = [];

    internal List<Action> Keys { get; } = [];
}

// Finds out whether a copy made before locking existed is still the source as it is now. Every element of the source
// must be found in the copy exactly once with the same content; the copy may hold more (the learner's own rows,
// which stay theirs). Personal fields (status, deadline, subjects, archived words, order of words) don't count
public static class ExistingCopyMatcher
{
    private const int ReasonsKept = 5;

    public static CopyMatch Match(Material copy, SyncContent content)
    {
        var reasons = new List<string>();
        var ambiguous = new List<string>();
        var keys = new List<Action>();

        if (Text(copy.Title) != Text(content.Title)) reasons.Add("The title was changed");
        if ((copy.Link ?? "") != (content.Link ?? "")) reasons.Add("The link was changed");
        if (Canon(copy.Content) != Canon(Stored(content.Content))) reasons.Add("The text was changed");

        // Notes: essays are the learner's writing and PDF notes never come from the library
        var notes = Pair(
            content.Notes,
            copy.Notes.Where(x => x.Type is not NoteType.essay and not NoteType.pdfAnnotation).ToList(),
            x => Join(x.Type.ToString(), Text(x.Title), Canon(Stored(x.TextContent)), Canon(x.DrawingContent)),
            x => Join(x.Type.ToString(), Text(x.Title), Canon(x.TextContent), Canon(x.DrawingContent)),
            x => $"Note \"{Short(x.Title)}\"", reasons, ambiguous);
        foreach (var (source, row) in notes) keys.Add(() => row.SourceKey = source.Key);

        var dictionaries = Pair(
            content.Dictionaries,
            copy.Dictionaries.ToList(),
            x => Join(Text(x.Title), Text(x.Description)),
            x => Join(Text(x.Title), Text(x.Description)),
            x => $"Dictionary \"{Short(x.Title)}\"", reasons, ambiguous);

        var entries = new Dictionary<SyncEntry, DictionaryEntry>();
        foreach (var (source, row) in dictionaries)
        {
            keys.Add(() => row.SourceKey = source.Key);
            foreach (var pair in Pair(
                         source.Entries,
                         row.Entries.ToList(),
                         x => WordPrint(x.Term, x.Translation, x.Transcription, x.PartOfSpeech?.ToString(),
                             DictionaryMapper.ArticleOf(x.PartOfSpeech, x.Article), x.GrammarInfo, x.Example,
                             x.ExampleTranslation, x.Note, x.Synonyms),
                         x => WordPrint(x.Term, x.Translation, x.Transcription, x.PartOfSpeech?.ToString(), x.Article,
                             x.GrammarInfo, x.Example, x.ExampleTranslation, x.Note, x.Synonyms),
                         x => $"Word \"{Short(x.Term)}\"", reasons, ambiguous))
            {
                entries[pair.Key] = pair.Value;
                var (word, entry) = (pair.Key, pair.Value);
                keys.Add(() => entry.SourceKey = word.Key);
            }
        }

        // A question points at the same note and word as in the source, so the links are part of what it is
        var noteIds = notes.ToDictionary(x => x.Key.Key, x => x.Value.Id);
        var entryIds = entries.ToDictionary(x => x.Key.Key, x => x.Value.Id);
        var questions = Pair(
            content.Questions,
            copy.Questions.Where(x => x.DeletedAt is null && x.IsActive).ToList(),
            x => Join(QuestionPrint(x.QuestionType.ToString(), x.Title, x.Answer, x.QuestionDifficulty.ToString(),
                    x.Explanation, x.VideoSeconds, x.Options.OrderBy(o => o.Position).Select(o => (o.Name, o.IsCorrect))),
                Link(x.NoteKey, noteIds), Link(x.EntryKey, entryIds)),
            x => Join(QuestionPrint(x.QuestionType.ToString(), x.Title, x.Answer, x.QuestionDifficulty.ToString(),
                    x.Explanation, x.VideoSeconds, x.Options.OrderBy(o => o.Position).Select(o => (o.Name, o.IsCorrect))),
                x.NoteId?.ToString() ?? "", x.DictionaryEntryId?.ToString() ?? ""),
            x => $"Question \"{Short(x.Title)}\"", reasons, ambiguous);

        foreach (var (source, row) in questions)
        {
            keys.Add(() => row.SourceKey = source.Key);
            // Same options in the same order, as the print says: paired by their place
            var options = row.Options.OrderBy(x => x.Position).ToList();
            foreach (var (option, index) in source.Options.OrderBy(x => x.Position).Select((x, i) => (x, i)))
            {
                var target = options[index];
                keys.Add(() => target.SourceKey = option.Key);
            }
        }

        var status = ambiguous.Count > 0 ? CopyMatchStatus.Ambiguous
            : reasons.Count > 0 ? CopyMatchStatus.Modified
            : CopyMatchStatus.Lockable;

        var match = new CopyMatch { Status = status };
        match.Reasons.AddRange(ambiguous.Select(x => $"{x} could be more than one row").Concat(reasons).Take(ReasonsKept));
        if (status == CopyMatchStatus.Lockable) match.Keys.AddRange(keys);
        return match;
    }

    // Gives the matched rows their keys and makes the copy follow the source
    public static void Lock(Material copy, CopyMatch match, SyncSourceType type, Guid sourceId, int version, DateTime now)
    {
        if (match.Status != CopyMatchStatus.Lockable)
            throw new InvalidOperationException("Only a copy that matches its source can be locked");

        foreach (var setKey in match.Keys) setKey();

        copy.SyncSourceType = type;
        copy.SyncSourceId = sourceId;
        copy.SyncedVersion = version;
        copy.SyncedAt = now;
        copy.LockedAt = now;
    }

    // Each source element to the one row with the same print. Twins on either side are unclear, a source element
    // without a row is a change; rows left over are the learner's own
    private static Dictionary<TSource, TRow> Pair<TSource, TRow>(
        IReadOnlyList<TSource> sources,
        IReadOnlyList<TRow> rows,
        Func<TSource, string> sourcePrint,
        Func<TRow, string> rowPrint,
        Func<TSource, string> label,
        List<string> reasons,
        List<string> ambiguous)
        where TSource : notnull
    {
        var pairs = new Dictionary<TSource, TRow>();
        var sourceCounts = sources.GroupBy(sourcePrint).ToDictionary(x => x.Key, x => x.Count());
        var rowsByPrint = rows.GroupBy(rowPrint).ToDictionary(x => x.Key, x => x.ToList());

        foreach (var source in sources)
        {
            var print = sourcePrint(source);
            var candidates = rowsByPrint.GetValueOrDefault(print) ?? [];

            if (candidates.Count == 0) reasons.Add($"{label(source)} is missing or was changed");
            else if (candidates.Count > 1 || sourceCounts[print] > 1) ambiguous.Add(label(source));
            else pairs[source] = candidates[0];
        }

        return pairs;
    }

    private static string WordPrint(string term, string translation, string? transcription, string? partOfSpeech,
        string? article, string? grammarInfo, string? example, string? exampleTranslation, string? note,
        IEnumerable<string> synonyms) =>
        Join(Text(term), Text(translation), Text(transcription), partOfSpeech ?? "", Text(article), Text(grammarInfo),
            Text(example), Text(exampleTranslation), Text(note), string.Join('\u001E', synonyms.Select(Text)));

    private static string QuestionPrint(string type, string title, string? answer, string difficulty, string? explanation,
        int? videoSeconds, IEnumerable<(string Name, bool IsCorrect)> options) =>
        Join(type, Text(title), Text(answer), difficulty, Text(explanation),
            videoSeconds?.ToString(CultureInfo.InvariantCulture) ?? "",
            string.Join('\u001E', options.Select(x => $"{Text(x.Name)}:{(x.IsCorrect ? 1 : 0)}")));

    // A link to an element of the source that has no row in the copy can't match anything
    private static string Link(Guid? key, Dictionary<Guid, Guid> ids) =>
        key is not Guid value ? "" : ids.TryGetValue(value, out var id) ? id.ToString() : $"missing:{value}";

    private static string Text(string? value) => LibrarySnapshotKeys.Text(value);

    private static string Join(params string[] parts) => string.Join('\u001F', parts);

    private static string Short(string? value)
    {
        var text = Text(value);
        return text.Length <= 60 ? text : $"{text[..60]}…";
    }

    private static JsonDocument? Stored(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Object } value ? RichTextJson.ToStored(value) : null;

    private static string Canon(JsonDocument? document) => document is null ? "" : Canon(document.RootElement);

    private static string Canon(JsonElement? element) =>
        element is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } value ? Canon(value) : "";

    // The database keeps JSON objects with their keys in its own order, so keys are sorted before comparing
    private static string Canon(JsonElement element)
    {
        var builder = new StringBuilder();
        Write(element, builder);
        return builder.ToString();
    }

    private static void Write(JsonElement element, StringBuilder builder)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                builder.Append('{');
                foreach (var property in element.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    builder.Append(JsonSerializer.Serialize(property.Name)).Append(':');
                    Write(property.Value, builder);
                    builder.Append(',');
                }
                builder.Append('}');
                break;
            case JsonValueKind.Array:
                builder.Append('[');
                foreach (var item in element.EnumerateArray())
                {
                    Write(item, builder);
                    builder.Append(',');
                }
                builder.Append(']');
                break;
            case JsonValueKind.String:
                builder.Append(JsonSerializer.Serialize(element.GetString()));
                break;
            default:
                builder.Append(element.GetRawText());
                break;
        }
    }
}

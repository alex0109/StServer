using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Application.Library;

// What giving keys to a new version found: kept keys, keys taken over from the current version, new keys, and the
// elements that could match more than one element of the current version (they get a new key, never a guessed one)
public class SnapshotKeyReport
{
    public int Kept { get; set; }
    public int Carried { get; set; }
    public int Created { get; set; }
    public List<string> Ambiguous { get; } = [];

    public bool HasAmbiguous => Ambiguous.Count > 0;
}

public static partial class LibrarySnapshotKeys
{
    private const int LabelLength = 60;

    // A copy can only follow a snapshot whose every element has a key. Essays are copied once, they don't need one
    public static bool IsKeyed(LibrarySnapshot snapshot) =>
        snapshot.Notes.All(x => x.SourceKey is not null)
        && snapshot.Dictionaries.All(x => x.SourceKey is not null)
        && snapshot.Dictionaries.SelectMany(x => x.Entries).All(x => x.SourceKey is not null)
        && snapshot.Questions.All(x => x.SourceKey is not null && x.Options.All(o => o.SourceKey is not null));

    // Gives every element of the next version a key. An element whose key the current version doesn't know (no key
    // yet, or a row the author made again) takes over the key of a current element the next version no longer has,
    // when exactly one such element on each side has the same content. Everything else keeps its key or gets a new one
    public static SnapshotKeyReport Complete(LibrarySnapshot next, LibrarySnapshot? current, Func<Guid>? newKey = null)
    {
        newKey ??= Guid.NewGuid;
        var report = new SnapshotKeyReport();

        Carry(next.Notes, current?.Notes ?? [], x => x.SourceKey, (x, key) => x.SourceKey = key,
            NoteFingerprint, x => Label("Note", x.Title), report, newKey);

        Carry(next.Dictionaries, current?.Dictionaries ?? [], x => x.SourceKey, (x, key) => x.SourceKey = key,
            DictionaryFingerprint, x => Label("Dictionary", x.Title), report, newKey);

        // A word may move to another dictionary and stay the same word
        Carry(next.Dictionaries.SelectMany(x => x.Entries).ToList(),
            current?.Dictionaries.SelectMany(x => x.Entries).ToList() ?? [],
            x => x.SourceKey, (x, key) => x.SourceKey = key,
            EntryFingerprint, x => Label("Word", x.Term), report, newKey);

        Carry(next.Questions, current?.Questions ?? [], x => x.SourceKey, (x, key) => x.SourceKey = key,
            QuestionFingerprint, x => Label("Question", x.Title), report, newKey);

        // Options are keyed inside their question: they carry over only between the same question of both versions
        var currentQuestions = (current?.Questions ?? [])
            .Where(x => x.SourceKey is not null)
            .GroupBy(x => x.SourceKey!.Value)
            .ToDictionary(x => x.Key, x => x.First());

        foreach (var question in next.Questions)
        {
            var before = currentQuestions.GetValueOrDefault(question.SourceKey!.Value);
            Carry(question.Options, before?.Options ?? [], x => x.SourceKey, (x, key) => x.SourceKey = key,
                OptionFingerprint, x => Label($"Option of \"{Short(question.Title)}\"", x.Name), report, newKey);
        }

        return report;
    }

    // Keys a file brings must be real and used once per kind, or two elements would land on one row of every copy
    public static List<string> FindKeyProblems(LibrarySnapshot snapshot)
    {
        var problems = new List<string>();

        Duplicates(snapshot.Notes.Select(x => x.SourceKey), "note", problems);
        Duplicates(snapshot.Dictionaries.Select(x => x.SourceKey), "dictionary", problems);
        Duplicates(snapshot.Dictionaries.SelectMany(x => x.Entries).Select(x => x.SourceKey), "word", problems);
        Duplicates(snapshot.Questions.Select(x => x.SourceKey), "question", problems);
        foreach (var (question, index) in snapshot.Questions.Select((x, i) => (x, i + 1)))
            Duplicates(question.Options.Select(x => x.SourceKey), $"option of question {index}", problems);

        return problems;
    }

    // Exact content after whitespace and Unicode normalization; letter case counts
    internal static string NoteFingerprint(LibraryNoteSnapshot x) =>
        Join(x.Type.ToString(), Text(x.Title), Json(x.TextContent), Json(x.DrawingContent), Text(x.EssayTask), Text(x.EssayFormat));

    internal static string DictionaryFingerprint(LibraryDictionarySnapshot x) =>
        Join(Text(x.Title), Text(x.Description));

    internal static string EntryFingerprint(LibraryEntrySnapshot x) =>
        Join(Text(x.Term), Text(x.Translation), Text(x.Transcription), x.PartOfSpeech?.ToString() ?? "", Text(x.Article),
            Text(x.GrammarInfo), Text(x.Example), Text(x.ExampleTranslation), Text(x.Note),
            string.Join('\u001E', x.Synonyms.Select(Text)));

    internal static string QuestionFingerprint(LibraryQuestionSnapshot x) =>
        Join(x.QuestionType.ToString(), Text(x.Title), Text(x.Answer), x.QuestionDifficulty.ToString(), Text(x.Explanation),
            x.VideoSeconds?.ToString(CultureInfo.InvariantCulture) ?? "",
            string.Join('\u001E', x.Options.OrderBy(o => o.Position).Select(OptionFingerprint)));

    internal static string OptionFingerprint(LibraryOptionSnapshot x) => Join(Text(x.Name), x.IsCorrect ? "1" : "0");

    internal static string Text(string? value) =>
        value is null ? "" : Spaces().Replace(value.Normalize(NormalizationForm.FormC), " ").Trim();

    // Written again token by token, so the same content in a pretty printed file and in the database compares equal
    private static string Json(JsonElement? element) =>
        element is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } value
            ? JsonSerializer.Serialize(value)
            : "";

    private static string Join(params string[] parts) => string.Join('\u001F', parts);

    private static void Carry<T>(
        IReadOnlyList<T> next,
        IReadOnlyList<T> current,
        Func<T, Guid?> getKey,
        Action<T, Guid> setKey,
        Func<T, string> fingerprint,
        Func<T, string> label,
        SnapshotKeyReport report,
        Func<Guid> newKey)
    {
        var currentKeys = current.Select(getKey).OfType<Guid>().ToHashSet();
        var nextKeys = next.Select(getKey).OfType<Guid>().ToHashSet();

        var candidates = next.Where(x => getKey(x) is not { } key || !currentKeys.Contains(key)).ToList();
        var free = current.Where(x => getKey(x) is { } key && !nextKeys.Contains(key)).ToList();

        var candidateCounts = candidates.GroupBy(fingerprint).ToDictionary(x => x.Key, x => x.Count());
        var freeByFingerprint = free.GroupBy(fingerprint).ToDictionary(x => x.Key, x => x.ToList());

        report.Kept += next.Count - candidates.Count;

        foreach (var element in candidates)
        {
            var print = fingerprint(element);
            var matches = freeByFingerprint.GetValueOrDefault(print) ?? [];

            if (matches.Count == 1 && candidateCounts[print] == 1)
            {
                setKey(element, getKey(matches[0])!.Value);
                report.Carried++;
                continue;
            }

            if (matches.Count > 0) report.Ambiguous.Add(label(element));
            if (getKey(element) is null) setKey(element, newKey());
            report.Created++;
        }
    }

    private static void Duplicates(IEnumerable<Guid?> keys, string kind, List<string> problems)
    {
        var seen = new HashSet<Guid>();
        foreach (var key in keys.OfType<Guid>())
        {
            if (key == Guid.Empty) problems.Add($"An empty {kind} key");
            else if (!seen.Add(key)) problems.Add($"The {kind} key {key} is used twice");
        }
    }

    private static string Label(string kind, string? text) => $"{kind} \"{Short(text)}\"";

    private static string Short(string? text)
    {
        var value = Text(text);
        return value.Length <= LabelLength ? value : $"{value[..LabelLength]}…";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

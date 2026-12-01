using System.Text.Json;
using Domain.Utility.Dictionary;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Domain.Utility.Question;

namespace Application.Sync;

// What a source gives its copies, whatever the source is (a library snapshot now, a group owner's material later).
// Every element has its key; questions point at notes and words by key. Rich text is in the editor's shape.
// Essays are not here: a copy gets them once, as the learner's own writing
public record SyncContent(
    int Version,
    string Title,
    MaterialType Type,
    string? Link,
    JsonElement? Content,
    IReadOnlyList<SyncNote> Notes,
    IReadOnlyList<SyncDictionary> Dictionaries,
    IReadOnlyList<SyncQuestion> Questions);

public record SyncNote(Guid Key, string Title, NoteType Type, JsonElement? TextContent, JsonElement? DrawingContent, int Order);

public record SyncDictionary(Guid Key, string Title, string? Description, IReadOnlyList<SyncEntry> Entries);

public record SyncEntry(
    Guid Key,
    string Term,
    string Translation,
    string? Transcription,
    PartOfSpeech? PartOfSpeech,
    string? Article,
    string? GrammarInfo,
    string? Example,
    string? ExampleTranslation,
    string? Note,
    IReadOnlyList<string> Synonyms,
    int Position);

public record SyncQuestion(
    Guid Key,
    string Title,
    string? Answer,
    QuestionType QuestionType,
    QuestionDifficulty QuestionDifficulty,
    string? Explanation,
    int? VideoSeconds,
    Guid? NoteKey,
    Guid? EntryKey,
    IReadOnlyList<SyncOption> Options);

public record SyncOption(Guid Key, string Name, int Position, bool IsCorrect);

// A source as it is now: its content, or gone (removed from the library, deleted). A source that exists but can't be
// followed (no keys yet) has neither: its copies wait
public record SyncLoad(SyncContent? Content, bool IsGone)
{
    public static readonly SyncLoad Gone = new(null, true);
    public static readonly SyncLoad NotReady = new(null, false);
}

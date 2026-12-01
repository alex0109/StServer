using Application.Interfaces;
using Application.Library;
using Domain.Utility.Library;
using Domain.Utility.Material;
using Domain.Utility.Note;

namespace Application.Sync;

// A library item's current snapshot as content for its copies
public class LibrarySnapshotSource : ISyncSource
{
    private readonly ILibraryRepository _library;

    public LibrarySnapshotSource(ILibraryRepository library)
    {
        _library = library;
    }

    public SyncSourceType Type => SyncSourceType.Library;

    public async Task<SyncLoad> LoadAsync(Guid sourceId)
    {
        var item = await _library.GetItemAsync(sourceId);
        if (item is null || item.Status != LibraryItemStatus.Published) return SyncLoad.Gone;

        var snapshot = LibrarySnapshotJson.FromDocument(item.Snapshot);
        return LibrarySnapshotKeys.IsKeyed(snapshot) ? new SyncLoad(ToContent(snapshot, item.Version), false) : SyncLoad.NotReady;
    }

    public static SyncContent ToContent(LibrarySnapshot snapshot, int version)
    {
        // Questions point at notes and words by their keys inside the snapshot; copies know them by source key
        var noteKeys = snapshot.Notes.ToDictionary(x => x.Key, x => x.SourceKey!.Value);
        var entryKeys = snapshot.Dictionaries.SelectMany(x => x.Entries).ToDictionary(x => x.Key, x => x.SourceKey!.Value);

        var order = 0;
        var notes = snapshot.Notes
            .Where(x => x.Type != NoteType.essay)
            .Select(x => new SyncNote(x.SourceKey!.Value, x.Title, x.Type, x.TextContent, x.DrawingContent, order++))
            .ToList();

        var dictionaries = snapshot.Dictionaries
            .Select(d => new SyncDictionary(d.SourceKey!.Value, d.Title, d.Description, d.Entries
                .Select(e => new SyncEntry(e.SourceKey!.Value, e.Term, e.Translation, e.Transcription, e.PartOfSpeech,
                    e.Article, e.GrammarInfo, e.Example, e.ExampleTranslation, e.Note, e.Synonyms, e.Position))
                .ToList()))
            .ToList();

        var questions = snapshot.Questions
            .Select(q => new SyncQuestion(q.SourceKey!.Value, q.Title, q.Answer, q.QuestionType, q.QuestionDifficulty,
                q.Explanation, q.VideoSeconds,
                q.NoteKey is int noteKey && noteKeys.TryGetValue(noteKey, out var note) ? note : null,
                q.EntryKey is int entryKey && entryKeys.TryGetValue(entryKey, out var entry) ? entry : null,
                q.Options.Select(o => new SyncOption(o.SourceKey!.Value, o.Name, o.Position, o.IsCorrect)).ToList()))
            .ToList();

        return new SyncContent(version, snapshot.Title, snapshot.Type, snapshot.Link, snapshot.Content, notes, dictionaries, questions);
    }
}

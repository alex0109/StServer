using System.Text.Json;
using Application.Library;
using Application.Sync;
using Domain.Entities;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Domain.Utility.Question;
using Shouldly;
using UnitTests.Library;

namespace UnitTests.Sync;

public class CopySynchronizerTests
{
    private static readonly DateTime Imported = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly Guid _learner = Guid.NewGuid();
    private readonly LibrarySnapshot _v1 = LibrarySnapshotMapper.FromMaterial(LibraryTestData.Material(Guid.NewGuid()));

    private LibrarySnapshot NextVersion() => LibrarySnapshotJson.FromDocument(LibrarySnapshotJson.ToDocument(_v1));

    private static SyncContent Content(LibrarySnapshot snapshot, int version) => LibrarySnapshotSource.ToContent(snapshot, version);

    private CopyForSync Copy(MaterialPodcast? podcast = null, MaterialVideo? video = null)
    {
        var material = LibrarySnapshotMapper.ToMaterial(_v1, Guid.NewGuid(), 1, _learner, Imported, locked: true);
        return new CopyForSync(material, podcast, video);
    }

    private static Question Open(Material material) => material.Questions.Single(x => x.QuestionType == QuestionType.Open);
    private static Question Choice(Material material) => material.Questions.Single(x => x.QuestionType == QuestionType.Options);
    private static DictionaryEntry Word(Material material, string term) =>
        material.Dictionaries.SelectMany(x => x.Entries).Single(x => x.Term == term);

    private static QuestionProgress Progress(Question question) => question.Progress = new QuestionProgress
    {
        QuestionId = question.Id, UserId = question.UserId, State = FlashcardState.Review, Reps = 4, CreatedAt = Imported,
    };

    private DictionaryEntryProgress Progress(DictionaryEntry entry) => entry.Progress = new DictionaryEntryProgress
    {
        EntryId = entry.Id, UserId = _learner, State = FlashcardState.Review, Reps = 4, CreatedAt = Imported,
    };

    [Fact]
    public void EditedText_UpdatesInPlace_AndKeepsProgress()
    {
        var copy = Copy();
        var question = Open(copy.Material);
        var id = question.Id;
        Progress(question);
        var next = NextVersion();
        next.Questions[0].Title = "What does the light phase make?";
        next.Questions[0].Explanation = "Energy for the cell";

        var result = CopySynchronizer.Apply(copy, Content(next, 2), Now);

        question.Id.ShouldBe(id);
        question.Title.ShouldBe("What does the light phase make?");
        question.Progress.ShouldNotBeNull();
        question.Version.ShouldBe(1);
        result.ProgressReset.ShouldBe(0);
        copy.Material.SyncedVersion.ShouldBe(2);
        copy.Material.SyncedAt.ShouldBe(Now);
    }

    [Fact]
    public void NewRightAnswer_ResetsProgress_ButSpacingAndCaseDoNot()
    {
        var copy = Copy();
        var open = Open(copy.Material);
        var choice = Choice(copy.Material);
        Progress(open);
        Progress(choice);

        var same = NextVersion();
        same.Questions[0].Answer = "  atp ";
        CopySynchronizer.Apply(copy, Content(same, 2), Now);
        open.Progress.ShouldNotBeNull();

        var next = NextVersion();
        next.Questions[0].Answer = "NADPH";
        // The other option is now the right one
        foreach (var option in next.Questions[1].Options) option.IsCorrect = !option.IsCorrect;

        var result = CopySynchronizer.Apply(copy, Content(next, 3), Now);

        open.Answer.ShouldBe("NADPH");
        open.Progress.ShouldBeNull();
        open.Version.ShouldBe(2);
        choice.Progress.ShouldBeNull();
        choice.Options.Single(x => x.IsCorrect).Name.ShouldBe("Nitrogen");
        result.ProgressReset.ShouldBe(2);
    }

    [Fact]
    public void Word_ResetsOnlyWhenTermOrTranslationChanges()
    {
        var copy = Copy();
        var chlorophyll = Word(copy.Material, "chlorophyll");
        var stroma = Word(copy.Material, "stroma");
        Progress(chlorophyll);
        Progress(stroma);
        var next = NextVersion();
        next.Dictionaries[0].Entries[0].Example = "Chlorophyll is green.";
        next.Dictionaries[0].Entries[1].Translation = "строма хлоропласта";

        var result = CopySynchronizer.Apply(copy, Content(next, 2), Now);

        chlorophyll.Example.ShouldBe("Chlorophyll is green.");
        chlorophyll.Progress.ShouldNotBeNull();
        stroma.Translation.ShouldBe("строма хлоропласта");
        stroma.Progress.ShouldBeNull();
        result.ProgressReset.ShouldBe(1);
    }

    [Fact]
    public void OwnRowsAndPersonalFields_AreNeverTouched()
    {
        var copy = Copy();
        var material = copy.Material;
        material.Status = MaterialStatus.finished;
        material.Deadline = new DateOnly(2027, 1, 1);
        Word(material, "chlorophyll").IsArchived = true;
        var ownQuestion = new Question
        {
            Id = Guid.NewGuid(), UserId = _learner, MaterialId = material.Id, Title = "Mine", Answer = "Mine",
            QuestionType = QuestionType.Open, CreatedAt = Now,
        };
        material.Questions.Add(ownQuestion);
        var dictionary = material.Dictionaries.Single();
        var ownWord = new DictionaryEntry
        {
            Id = Guid.NewGuid(), DictionaryId = dictionary.Id, Term = "granum", Translation = "грана", Position = 7, CreatedAt = Now,
        };
        dictionary.Entries.Add(ownWord);
        var next = NextVersion();
        next.Title = "Photosynthesis, revised";

        CopySynchronizer.Apply(copy, Content(next, 2), Now);

        material.Title.ShouldBe("Photosynthesis, revised");
        material.Status.ShouldBe(MaterialStatus.finished);
        material.Deadline.ShouldBe(new DateOnly(2027, 1, 1));
        Word(material, "chlorophyll").IsArchived.ShouldBeTrue();
        material.Questions.ShouldContain(ownQuestion);
        ownQuestion.Title.ShouldBe("Mine");
        ownQuestion.DeletedAt.ShouldBeNull();
        dictionary.Entries.ShouldContain(ownWord);
        ownWord.Position.ShouldBe(7);
    }

    [Fact]
    public void NewElements_AreAdded_WithTheirKeys()
    {
        var copy = Copy();
        var next = NextVersion();
        next.Questions.Add(new LibraryQuestionSnapshot
        {
            SourceKey = Guid.NewGuid(), Title = "New one", Answer = "Yes", QuestionType = QuestionType.Open,
            QuestionDifficulty = QuestionDifficulty.Medium,
        });
        next.Dictionaries[0].Entries.Add(new LibraryEntrySnapshot
        {
            Key = 99, SourceKey = Guid.NewGuid(), Term = "thylakoid", Translation = "тилакоїд", Position = 2,
        });

        var result = CopySynchronizer.Apply(copy, Content(next, 2), Now);

        copy.Material.Questions.Single(x => x.Title == "New one").SourceKey.ShouldBe(next.Questions[^1].SourceKey);
        Word(copy.Material, "thylakoid").SourceKey.ShouldBe(next.Dictionaries[0].Entries[^1].SourceKey);
        result.Added.ShouldBe(2);
    }

    [Fact]
    public void RemovedQuestion_IsDeletedSoftly_AndKeepsItsHistory()
    {
        var copy = Copy();
        var choice = Choice(copy.Material);
        choice.Results.Add(new Result { Id = Guid.NewGuid(), IsCorrect = true, Score = 1, Weight = 1, AnsweredAt = Imported });
        var next = NextVersion();
        next.Questions.RemoveAt(1);

        var result = CopySynchronizer.Apply(copy, Content(next, 2), Now);

        copy.Material.Questions.ShouldContain(choice);
        choice.DeletedAt.ShouldBe(Now);
        choice.IsActive.ShouldBeFalse();
        choice.Results.Count.ShouldBe(1);
        result.Removed.ShouldBe(1);
    }

    [Fact]
    public void RemovedWord_Goes_AndTheLearnersQuestionAboutItStays()
    {
        var copy = Copy();
        var stroma = Word(copy.Material, "stroma");
        var own = new Question
        {
            Id = Guid.NewGuid(), UserId = _learner, MaterialId = copy.Material.Id, DictionaryEntryId = stroma.Id,
            Title = "stroma?", Answer = "строма", QuestionType = QuestionType.Open, CreatedAt = Now,
        };
        copy.Material.Questions.Add(own);
        var next = NextVersion();
        next.Dictionaries[0].Entries.RemoveAt(1);

        CopySynchronizer.Apply(copy, Content(next, 2), Now);

        copy.Material.Dictionaries.Single().Entries.ShouldNotContain(stroma);
        own.DictionaryEntryId.ShouldBeNull();
        own.DeletedAt.ShouldBeNull();
    }

    [Fact]
    public void RemovedContainers_WithTheLearnersRows_BecomeTheirs()
    {
        var copy = Copy();
        var note = copy.Material.Notes.Single(x => x.Type == NoteType.text);
        var dictionary = copy.Material.Dictionaries.Single();
        copy.Material.Questions.Add(new Question
        {
            Id = Guid.NewGuid(), UserId = _learner, MaterialId = copy.Material.Id, NoteId = note.Id, Title = "From my note",
            Answer = "Yes", QuestionType = QuestionType.Open, CreatedAt = Now,
        });
        dictionary.Entries.Add(new DictionaryEntry
        {
            Id = Guid.NewGuid(), DictionaryId = dictionary.Id, Term = "granum", Translation = "грана", CreatedAt = Now,
        });
        var next = NextVersion();
        next.Notes.RemoveAll(x => x.Type == NoteType.text);
        next.Questions.ForEach(x => x.NoteKey = null);
        next.Dictionaries.Clear();
        next.Questions.RemoveAll(x => x.EntryKey is not null);

        var result = CopySynchronizer.Apply(copy, Content(next, 2), Now);

        copy.Material.Notes.ShouldContain(note);
        note.SourceKey.ShouldBeNull();
        copy.Material.Dictionaries.ShouldContain(dictionary);
        dictionary.SourceKey.ShouldBeNull();
        dictionary.Entries.Select(x => x.Term).ShouldBe(["granum"]);
        result.Detached.ShouldBe(2);
    }

    [Fact]
    public void RemovedNote_WithOnlyLibraryQuestions_Goes_AndTheQuestionsAreUnlinkedFirst()
    {
        var copy = Copy();
        var note = copy.Material.Notes.Single(x => x.Type == NoteType.text);
        var open = Open(copy.Material);
        open.NoteId.ShouldBe(note.Id);
        var next = NextVersion();
        next.Notes.RemoveAll(x => x.Type == NoteType.text);
        next.Questions.ForEach(x => x.NoteKey = null);

        CopySynchronizer.Apply(copy, Content(next, 2), Now);

        copy.Material.Notes.ShouldNotContain(note);
        open.NoteId.ShouldBeNull();
        open.DeletedAt.ShouldBeNull();
    }

    [Fact]
    public void ChangedTextOrLink_MarksThePodcastAndSubtitlesStale()
    {
        var podcast = new MaterialPodcast
        {
            Id = Guid.NewGuid(), Language = "en", Script = JsonDocument.Parse("{}"), CreatedAt = Imported,
        };
        var video = new MaterialVideo
        {
            Id = Guid.NewGuid(), VideoId = "abc", Language = "en", Transcript = JsonDocument.Parse("{}"), CreatedAt = Imported,
        };
        var copy = Copy(podcast, video);

        var titleOnly = NextVersion();
        titleOnly.Dictionaries[0].Title = "Key terms";
        CopySynchronizer.Apply(copy, Content(titleOnly, 2), Now);
        podcast.StaleAt.ShouldBeNull();
        video.StaleAt.ShouldBeNull();

        var next = NextVersion();
        next.Notes[0].TextContent = JsonSerializer.SerializeToElement(new
        {
            type = "doc", content = new[] { new { type = "paragraph", content = new[] { new { type = "text", text = "NADPH too" } } } },
        });
        next.Link = "https://example.com/video";

        CopySynchronizer.Apply(copy, Content(next, 3), Now);

        podcast.StaleAt.ShouldBe(Now);
        video.StaleAt.ShouldBe(Now);
    }

    [Fact]
    public void TheSameVersionAgain_ChangesNothing()
    {
        var copy = Copy();
        var next = NextVersion();
        next.Questions[0].Title = "Changed once";
        CopySynchronizer.Apply(copy, Content(next, 2), Now);
        var updatedAt = copy.Material.UpdatedAt;

        var again = CopySynchronizer.Apply(copy, Content(next, 2), Now.AddHours(1));

        again.Changed.ShouldBeFalse();
        again.ProgressReset.ShouldBe(0);
        copy.Material.UpdatedAt.ShouldBe(updatedAt);
    }

    [Fact]
    public void AWordMovedToAnotherDictionary_StaysTheSameWord()
    {
        var copy = Copy();
        var stroma = Word(copy.Material, "stroma");
        Progress(stroma);
        var next = NextVersion();
        var moved = next.Dictionaries[0].Entries[1];
        next.Dictionaries[0].Entries.RemoveAt(1);
        next.Dictionaries.Add(new LibraryDictionarySnapshot { SourceKey = Guid.NewGuid(), Title = "Parts", Entries = [moved] });

        CopySynchronizer.Apply(copy, Content(next, 2), Now);

        var parts = copy.Material.Dictionaries.Single(x => x.Title == "Parts");
        stroma.DictionaryId.ShouldBe(parts.Id);
        stroma.Progress.ShouldNotBeNull();
    }
}

using Application.Library;
using Application.Sync;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Question;
using Shouldly;
using UnitTests.Library;

namespace UnitTests.Sync;

public class ExistingCopyMatcherTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly LibrarySnapshot _snapshot = LibrarySnapshotMapper.FromMaterial(LibraryTestData.Material(Guid.NewGuid()));
    private readonly Guid _itemId = Guid.NewGuid();

    private SyncContent Content => LibrarySnapshotSource.ToContent(_snapshot, 3);

    // A copy as one was made before locking: rows without keys, nothing to follow
    private Material OldCopy()
    {
        var copy = LibrarySnapshotMapper.ToMaterial(_snapshot, _itemId, 1, Guid.NewGuid(), Now.AddDays(-30));
        copy.SyncSourceType = null;
        copy.SyncSourceId = null;
        copy.SyncedVersion = null;
        copy.SyncedAt = null;
        foreach (var note in copy.Notes) note.SourceKey = null;
        foreach (var dictionary in copy.Dictionaries)
        {
            dictionary.SourceKey = null;
            foreach (var entry in dictionary.Entries) entry.SourceKey = null;
        }
        foreach (var question in copy.Questions)
        {
            question.SourceKey = null;
            foreach (var option in question.Options) option.SourceKey = null;
        }
        return copy;
    }

    [Fact]
    public void AnUnchangedCopy_IsLocked_WithEveryKey()
    {
        var copy = OldCopy();

        var match = ExistingCopyMatcher.Match(copy, Content);
        match.Status.ShouldBe(CopyMatchStatus.Lockable);
        ExistingCopyMatcher.Lock(copy, match, SyncSourceType.Library, _itemId, 3, Now);

        copy.LockedAt.ShouldBe(Now);
        copy.SyncSourceId.ShouldBe(_itemId);
        copy.SyncedVersion.ShouldBe(3);
        copy.Questions.Select(x => x.SourceKey).ShouldBe(_snapshot.Questions.Select(x => x.SourceKey));
        copy.Questions.SelectMany(x => x.Options).Select(x => x.SourceKey)
            .ShouldBe(_snapshot.Questions.SelectMany(x => x.Options).Select(x => x.SourceKey));
        copy.Notes.Select(x => x.SourceKey).ShouldBe(_snapshot.Notes.Select(x => x.SourceKey));
        copy.Dictionaries.Single().SourceKey.ShouldBe(_snapshot.Dictionaries[0].SourceKey);
        copy.Dictionaries.Single().Entries.Select(x => x.SourceKey).ShouldBe(_snapshot.Dictionaries[0].Entries.Select(x => x.SourceKey));
    }

    [Fact]
    public void TheLearnersOwnRowsAndPersonalFields_DontStopIt()
    {
        var copy = OldCopy();
        copy.Status = MaterialStatus.finished;
        var dictionary = copy.Dictionaries.Single();
        dictionary.Entries.First().IsArchived = true;
        // The learner put the words in another order
        foreach (var entry in dictionary.Entries) entry.Position = 10 - entry.Position;
        dictionary.Entries.Add(new DictionaryEntry
        {
            Id = Guid.NewGuid(), DictionaryId = dictionary.Id, Term = "granum", Translation = "грана", CreatedAt = Now,
        });
        var own = new Question
        {
            Id = Guid.NewGuid(), UserId = copy.UserId, MaterialId = copy.Id, Title = "Mine", Answer = "Mine",
            QuestionType = QuestionType.Open, CreatedAt = Now,
        };
        copy.Questions.Add(own);

        var match = ExistingCopyMatcher.Match(copy, Content);
        ExistingCopyMatcher.Lock(copy, match, SyncSourceType.Library, _itemId, 3, Now);

        match.Status.ShouldBe(CopyMatchStatus.Lockable);
        own.SourceKey.ShouldBeNull();
        dictionary.Entries.Single(x => x.Term == "granum").SourceKey.ShouldBeNull();
    }

    [Fact]
    public void AnEditedQuestion_KeepsTheCopyAsItIs()
    {
        var copy = OldCopy();
        copy.Questions.First(x => x.QuestionType == QuestionType.Open).Answer = "Glucose";

        var match = ExistingCopyMatcher.Match(copy, Content);

        match.Status.ShouldBe(CopyMatchStatus.Modified);
        match.Reasons.ShouldContain(x => x.Contains("Question"));
        Should.Throw<InvalidOperationException>(() => ExistingCopyMatcher.Lock(copy, match, SyncSourceType.Library, _itemId, 3, Now));
        copy.LockedAt.ShouldBeNull();
    }

    [Fact]
    public void ADeletedWordOrARenamedMaterial_IsAChange()
    {
        var withoutWord = OldCopy();
        var dictionary = withoutWord.Dictionaries.Single();
        dictionary.Entries.Remove(dictionary.Entries.Last());
        ExistingCopyMatcher.Match(withoutWord, Content).Status.ShouldBe(CopyMatchStatus.Modified);

        var renamed = OldCopy();
        renamed.Title = "My photosynthesis";
        var match = ExistingCopyMatcher.Match(renamed, Content);
        match.Status.ShouldBe(CopyMatchStatus.Modified);
        match.Reasons.ShouldContain("The title was changed");
    }

    [Fact]
    public void AQuestionOnlySoftDeleted_IsMissing()
    {
        var copy = OldCopy();
        var question = copy.Questions.First();
        question.IsActive = false;
        question.DeletedAt = Now;

        ExistingCopyMatcher.Match(copy, Content).Status.ShouldBe(CopyMatchStatus.Modified);
    }

    [Fact]
    public void Twins_AreNeverGuessed()
    {
        // The library has the same question twice
        _snapshot.Questions.Add(new LibraryQuestionSnapshot
        {
            SourceKey = Guid.NewGuid(), Title = _snapshot.Questions[1].Title, QuestionType = QuestionType.Options,
            QuestionDifficulty = _snapshot.Questions[1].QuestionDifficulty,
            Options = _snapshot.Questions[1].Options
                .Select(x => new LibraryOptionSnapshot { SourceKey = Guid.NewGuid(), Name = x.Name, Position = x.Position, IsCorrect = x.IsCorrect })
                .ToList(),
        });
        var copy = OldCopy();

        var match = ExistingCopyMatcher.Match(copy, Content);

        match.Status.ShouldBe(CopyMatchStatus.Ambiguous);
        match.Reasons.ShouldContain(x => x.Contains("more than one"));
    }

    [Fact]
    public void ACopyOfAnOlderVersion_StaysAsItIs()
    {
        var copy = OldCopy();
        // The library added a question after this copy was made
        _snapshot.Questions.Add(new LibraryQuestionSnapshot
        {
            SourceKey = Guid.NewGuid(), Title = "New in version 3", Answer = "Yes", QuestionType = QuestionType.Open,
            QuestionDifficulty = QuestionDifficulty.Easy,
        });

        ExistingCopyMatcher.Match(copy, Content).Status.ShouldBe(CopyMatchStatus.Modified);
    }
}

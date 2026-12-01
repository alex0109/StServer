using Application.Library;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Question;
using Shouldly;

namespace UnitTests.Library;

public class LibrarySnapshotKeysTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static LibraryQuestionSnapshot Question(string title, Guid? key = null, params (string Name, bool Correct)[] options) => new()
    {
        SourceKey = key,
        Title = title,
        Answer = options.Length == 0 ? "Answer" : null,
        QuestionType = options.Length == 0 ? QuestionType.Open : QuestionType.Options,
        QuestionDifficulty = QuestionDifficulty.Easy,
        Options = options.Select((x, i) => new LibraryOptionSnapshot { Name = x.Name, IsCorrect = x.Correct, Position = i }).ToList(),
    };

    private static LibrarySnapshot Snapshot(params LibraryQuestionSnapshot[] questions) => new()
    {
        Title = "German A1",
        Type = MaterialType.practice,
        Questions = [..questions],
    };

    [Fact]
    public void KeyFromOrigin_IsTheSameEveryTime_AndAVersion5Uuid()
    {
        var origin = Guid.NewGuid();

        var key = SourceKeys.FromOrigin(origin);

        SourceKeys.FromOrigin(origin).ShouldBe(key);
        SourceKeys.FromOrigin(Guid.NewGuid()).ShouldNotBe(key);
        key.ShouldNotBe(origin);
        key.Version.ShouldBe(5);
    }

    [Fact]
    public void FromMaterial_KeysEveryElement_ByItsRow()
    {
        var material = LibraryTestData.Material(Guid.NewGuid());

        var snapshot = LibrarySnapshotMapper.FromMaterial(material);
        var again = LibrarySnapshotMapper.FromMaterial(material);

        LibrarySnapshotKeys.IsKeyed(snapshot).ShouldBeTrue();
        snapshot.Notes[0].SourceKey.ShouldBe(SourceKeys.FromOrigin(material.Notes.First().Id));
        snapshot.Dictionaries[0].Entries[1].SourceKey
            .ShouldBe(SourceKeys.FromOrigin(material.Dictionaries.Single().Entries.Single(x => x.Term == "stroma").Id));
        var options = material.Questions.Single(x => x.QuestionType == QuestionType.Options).Options.OrderBy(x => x.Position);
        snapshot.Questions[1].Options.Select(x => x.SourceKey).ShouldBe(options.Select(x => (Guid?)SourceKeys.FromOrigin(x.Id)));
        // A new snapshot of the same rows has the same keys
        again.Questions.Select(x => x.SourceKey).ShouldBe(snapshot.Questions.Select(x => x.SourceKey));
    }

    [Fact]
    public void NewItem_GetsKeysForWhatHasNone_AndKeepsTheOnesItHas()
    {
        var own = Guid.NewGuid();
        var snapshot = Snapshot(Question("One", own), Question("Two"));

        var report = LibrarySnapshotKeys.Complete(snapshot, current: null);

        snapshot.Questions[0].SourceKey.ShouldBe(own);
        snapshot.Questions[1].SourceKey.ShouldNotBeNull();
        report.Created.ShouldBe(2);
        report.HasAmbiguous.ShouldBeFalse();
        LibrarySnapshotKeys.IsKeyed(snapshot).ShouldBeTrue();
    }

    [Fact]
    public void NextVersionWithoutKeys_TakesTheKeysOfTheSameContent()
    {
        var current = Snapshot(Question("One"), Question("Two"));
        LibrarySnapshotKeys.Complete(current, null);
        // A file brings the same questions with no keys, the second one corrected, and a new one
        var next = Snapshot(Question(" One "), Question("Two, corrected"), Question("Three"));

        var report = LibrarySnapshotKeys.Complete(next, current);

        next.Questions[0].SourceKey.ShouldBe(current.Questions[0].SourceKey);
        next.Questions[1].SourceKey.ShouldNotBe(current.Questions[1].SourceKey);
        next.Questions[2].SourceKey.ShouldNotBeNull();
        report.Carried.ShouldBe(1);
        report.Created.ShouldBe(2);
    }

    [Fact]
    public void ARowMadeAgain_KeepsTheKeyOfTheSameContent()
    {
        var current = Snapshot(Question("One", Guid.NewGuid()), Question("Two", Guid.NewGuid()));
        // The author deleted "Two" and wrote it again: a new row, so a new key from it
        var next = Snapshot(Question("One", current.Questions[0].SourceKey), Question("Two", Guid.NewGuid()));

        var report = LibrarySnapshotKeys.Complete(next, current);

        next.Questions[1].SourceKey.ShouldBe(current.Questions[1].SourceKey);
        report.Kept.ShouldBeGreaterThanOrEqualTo(1);
        report.Carried.ShouldBe(1);
    }

    [Fact]
    public void TwinElements_AreNeverGuessed()
    {
        var current = Snapshot(Question("Same", Guid.NewGuid()), Question("Same", Guid.NewGuid()));
        var next = Snapshot(Question("Same"), Question("Same"));

        var report = LibrarySnapshotKeys.Complete(next, current);

        report.Ambiguous.Count.ShouldBe(2);
        report.Carried.ShouldBe(0);
        var oldKeys = current.Questions.Select(x => x.SourceKey).ToList();
        next.Questions.ShouldAllBe(x => x.SourceKey != null && !oldKeys.Contains(x.SourceKey));
        next.Questions[0].SourceKey.ShouldNotBe(next.Questions[1].SourceKey);
    }

    [Fact]
    public void Options_CarryOverInsideTheSameQuestion()
    {
        var current = Snapshot(Question("Pick", Guid.NewGuid(), ("Yes", true), ("No", false)));
        LibrarySnapshotKeys.Complete(current, null);
        var next = Snapshot(Question("Pick", current.Questions[0].SourceKey, ("Yes", true), ("No", false), ("Maybe", false)));

        LibrarySnapshotKeys.Complete(next, current);

        next.Questions[0].Options[0].SourceKey.ShouldBe(current.Questions[0].Options[0].SourceKey);
        next.Questions[0].Options[1].SourceKey.ShouldBe(current.Questions[0].Options[1].SourceKey);
        next.Questions[0].Options[2].SourceKey.ShouldNotBeNull();
    }

    [Fact]
    public void KeysInAFile_MustBeRealAndUsedOnce()
    {
        var key = Guid.NewGuid();
        var snapshot = Snapshot(Question("One", key), Question("Two", key), Question("Three", Guid.Empty));

        var problems = LibrarySnapshotKeys.FindKeyProblems(snapshot);

        problems.ShouldContain(x => x.Contains("used twice"));
        problems.ShouldContain(x => x.Contains("empty"));
        LibrarySnapshotValidator.FindProblems(snapshot).ShouldContain(x => x.Contains("used twice"));
    }

    [Fact]
    public void Copy_KeepsTheKeys_AndFollowsTheItem()
    {
        var snapshot = LibrarySnapshotMapper.FromMaterial(LibraryTestData.Material(Guid.NewGuid()));
        var itemId = Guid.NewGuid();

        var copy = LibrarySnapshotMapper.ToMaterial(snapshot, itemId, 3, Guid.NewGuid(), Now, locked: true);

        copy.SyncSourceType.ShouldBe(SyncSourceType.Library);
        copy.SyncSourceId.ShouldBe(itemId);
        copy.SyncedVersion.ShouldBe(3);
        copy.LockedAt.ShouldBe(Now);
        copy.Notes.Select(x => x.SourceKey).ShouldBe(snapshot.Notes.Select(x => x.SourceKey));
        copy.Dictionaries.Single().SourceKey.ShouldBe(snapshot.Dictionaries[0].SourceKey);
        copy.Dictionaries.Single().Entries.Select(x => x.SourceKey)
            .ShouldBe(snapshot.Dictionaries[0].Entries.Select(x => x.SourceKey));
        copy.Questions.Select(x => x.SourceKey).ShouldBe(snapshot.Questions.Select(x => x.SourceKey));
        copy.Questions.SelectMany(x => x.Options).Select(x => x.SourceKey)
            .ShouldBe(snapshot.Questions.SelectMany(x => x.Options).Select(x => x.SourceKey));
    }

    [Fact]
    public void Copy_IsNotLocked_UnlessAskedAndFullyKeyed()
    {
        var keyed = LibrarySnapshotMapper.FromMaterial(LibraryTestData.Material(Guid.NewGuid()));
        var unkeyed = Snapshot(Question("No key yet"));

        LibrarySnapshotMapper.ToMaterial(keyed, Guid.NewGuid(), 1, Guid.NewGuid(), Now).LockedAt.ShouldBeNull();

        var copy = LibrarySnapshotMapper.ToMaterial(unkeyed, Guid.NewGuid(), 1, Guid.NewGuid(), Now, locked: true);
        copy.LockedAt.ShouldBeNull();
        copy.SyncSourceType.ShouldBe(SyncSourceType.Library);
        copy.Questions.Single().SourceKey.ShouldBeNull();
    }
}

using Application.DTOs.Dictionary;
using Application.DTOs.Material;
using Application.DTOs.Note;
using Application.DTOs.Question;
using Application.Exceptions;
using Application.Interfaces;
using Application.Services;
using Application.Sync;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Domain.Utility.Question;
using Moq;
using Shouldly;

namespace UnitTests.Sync;

// What a locked library copy lets the learner change: their own rows and personal fields, never the library's rows
public class LockedCopyRulesTests
{
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _materialId = Guid.NewGuid();
    private readonly Guid _dictionaryId = Guid.NewGuid();
    private readonly Mock<IUserContext> _user = new();
    private readonly Mock<ILimitLock> _limitLock = new();
    private readonly Mock<ICopyLocks> _locks = new();

    public LockedCopyRulesTests()
    {
        _user.Setup(x => x.UserId).Returns(_userId);
        _limitLock.Setup(x => x.AcquireAsync(It.IsAny<Application.Constants.LimitScope>(), It.IsAny<Guid>()))
            .ReturnsAsync(new Mock<ILimitLockScope>().Object);
        _locks.Setup(x => x.IsMaterialLockedAsync(_materialId)).ReturnsAsync(true);
        _locks.Setup(x => x.IsDictionaryLockedAsync(_dictionaryId)).ReturnsAsync(true);
    }

    private Question Question(Guid? sourceKey) => new()
    {
        Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "What?", Answer = "This",
        QuestionType = QuestionType.Open, SourceKey = sourceKey, CreatedAt = DateTime.UtcNow,
    };

    private QuestionService Questions(Question question, Mock<IQuestionRepository>? repo = null)
    {
        repo ??= new Mock<IQuestionRepository>();
        repo.Setup(x => x.GetByIdQuestionAsync(_materialId, question.Id, _userId)).ReturnsAsync(question);
        return new QuestionService(repo.Object, _user.Object, Mock.Of<IOptionService>(), _limitLock.Object, locks: _locks.Object);
    }

    [Fact]
    public async Task LibraryQuestion_CantBeEditedOrDeleted()
    {
        var question = Question(Guid.NewGuid());
        var repo = new Mock<IQuestionRepository>();
        var sut = Questions(question, repo);

        await Should.ThrowAsync<ForbiddenException>(() =>
            sut.UpdateQuestionAsync(_materialId, question.Id, new QuestionUpdateDto { Title = "Mine now" }));
        await Should.ThrowAsync<ForbiddenException>(() => sut.DeleteQuestionAsync(_materialId, question.Id));

        question.Title.ShouldBe("What?");
        question.DeletedAt.ShouldBeNull();
        repo.Verify(x => x.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task OwnQuestion_InALockedCopy_StaysEditable()
    {
        var question = Question(sourceKey: null);
        var sut = Questions(question);

        await sut.UpdateQuestionAsync(_materialId, question.Id, new QuestionUpdateDto { Title = "Better" });
        (await sut.DeleteQuestionAsync(_materialId, question.Id)).ShouldBeTrue();

        question.Title.ShouldBe("Better");
        question.DeletedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task LibraryQuestion_OfAnUnlockedCopy_IsEditable()
    {
        var question = Question(Guid.NewGuid());
        _locks.Setup(x => x.IsMaterialLockedAsync(_materialId)).ReturnsAsync(false);

        await Questions(question).UpdateQuestionAsync(_materialId, question.Id, new QuestionUpdateDto { Title = "Mine now" });

        question.Title.ShouldBe("Mine now");
    }

    private (DictionaryService Sut, Mock<IDictionaryRepository> Repo) Dictionaries(DictionaryEntry entry)
    {
        var repo = new Mock<IDictionaryRepository>();
        repo.Setup(x => x.GetEntryByIdAsync(entry.Id, _userId)).ReturnsAsync(entry);
        repo.Setup(x => x.GetEntriesByDictionaryIdAsync(_dictionaryId, _userId)).ReturnsAsync([entry]);
        repo.Setup(x => x.DeleteEntryAsync(entry.Id, _userId)).ReturnsAsync(true);
        var sut = new DictionaryService(repo.Object, Mock.Of<IMaterialRepository>(), _user.Object, _limitLock.Object,
            locks: _locks.Object);
        return (sut, repo);
    }

    private DictionaryEntry Entry(Guid? sourceKey) => new()
    {
        Id = Guid.NewGuid(), DictionaryId = _dictionaryId, Term = "der Tisch", Translation = "стіл",
        SourceKey = sourceKey, CreatedAt = DateTime.UtcNow,
    };

    [Fact]
    public async Task LibraryWord_CanBeArchived_ButNotChangedMovedOrDeleted()
    {
        var entry = Entry(Guid.NewGuid());
        var (sut, repo) = Dictionaries(entry);

        await sut.UpdateEntryAsync(entry.Id, new DictionaryEntryUpdateDto { IsArchived = true });
        entry.IsArchived.ShouldBeTrue();

        await Should.ThrowAsync<ForbiddenException>(() =>
            sut.UpdateEntryAsync(entry.Id, new DictionaryEntryUpdateDto { Translation = "столик", IsArchived = false }));
        entry.Translation.ShouldBe("стіл");

        await Should.ThrowAsync<ForbiddenException>(() => sut.DeleteEntryAsync(entry.Id));
        repo.Verify(x => x.DeleteEntryAsync(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);

        await Should.ThrowAsync<ForbiddenException>(() =>
            sut.ReorderEntriesAsync(_dictionaryId, new DictionaryEntriesReorderDto { EntryIds = [entry.Id] }));
    }

    [Fact]
    public async Task OwnWord_InALockedCopy_StaysEditable()
    {
        var entry = Entry(sourceKey: null);
        var (sut, _) = Dictionaries(entry);

        await sut.UpdateEntryAsync(entry.Id, new DictionaryEntryUpdateDto { Translation = "столик" });
        (await sut.DeleteEntryAsync(entry.Id)).ShouldBeTrue();

        entry.Translation.ShouldBe("столик");
    }

    [Fact]
    public async Task LibraryDictionary_CantBeRenamedOrDeleted()
    {
        var dictionary = new Dictionary
        {
            Id = _dictionaryId, UserId = _userId, MaterialId = _materialId, Title = "Words", SourceKey = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
        };
        var repo = new Mock<IDictionaryRepository>();
        repo.Setup(x => x.GetByIdAsync(_dictionaryId, _userId)).ReturnsAsync(dictionary);
        var sut = new DictionaryService(repo.Object, Mock.Of<IMaterialRepository>(), _user.Object, _limitLock.Object,
            locks: _locks.Object);

        await Should.ThrowAsync<ForbiddenException>(() => sut.UpdateAsync(_dictionaryId, new DictionaryUpdateDto { Title = "Mine" }));
        await Should.ThrowAsync<ForbiddenException>(() => sut.DeleteAsync(_dictionaryId));

        dictionary.Title.ShouldBe("Words");
        repo.Verify(x => x.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task LibraryNote_CantBeEditedOrDeleted()
    {
        var note = new Note
        {
            Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "Rules", Type = NoteType.text,
            SourceKey = Guid.NewGuid(),
        };
        var repo = new Mock<INoteRepository>();
        repo.Setup(x => x.GetByIdAsync(note.Id, _materialId, _userId)).ReturnsAsync(note);
        var sut = new NoteService(repo.Object, _user.Object, _limitLock.Object, locks: _locks.Object);

        await Should.ThrowAsync<ForbiddenException>(() => sut.UpdateAsync(note.Id, _materialId, new NoteUpdateDto { Title = "Mine" }));
        await Should.ThrowAsync<ForbiddenException>(() => sut.DeleteAsync(note.Id, _materialId));

        note.Title.ShouldBe("Rules");
        repo.Verify(x => x.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    private Material LockedMaterial() => new()
    {
        Id = _materialId, UserId = _userId, Title = "German A1", Type = MaterialType.practice, Status = MaterialStatus.tolearn,
        IsActive = true, CreatedAt = DateTime.UtcNow, LockedAt = DateTime.UtcNow,
    };

    [Fact]
    public async Task LockedMaterial_KeepsItsStatusPersonal_ButNotItsTitleOrText()
    {
        var material = LockedMaterial();
        var repo = new Mock<IMaterialRepository>();
        repo.Setup(x => x.GetByIdAsync(_materialId, _userId)).ReturnsAsync(material);
        var sut = new MaterialService(repo.Object, Mock.Of<IAssessmentRepository>(), _user.Object, _limitLock.Object);

        await sut.UpdateAsync(_materialId, new MaterialUpdateDto { Status = MaterialStatus.inprocess });
        material.Status.ShouldBe(MaterialStatus.inprocess);

        await Should.ThrowAsync<ForbiddenException>(() => sut.UpdateAsync(_materialId, new MaterialUpdateDto { Title = "Mine" }));
        await Should.ThrowAsync<ForbiddenException>(() => sut.UpdateAsync(_materialId, new MaterialUpdateDto { Link = "https://example.com" }));
        material.Title.ShouldBe("German A1");
    }

    [Fact]
    public async Task LockedMaterial_IsNotSharedByItsOwnLink()
    {
        var repo = new Mock<IMaterialRepository>();
        repo.Setup(x => x.GetByIdAsync(_materialId, _userId)).ReturnsAsync(LockedMaterial());
        var shares = new Mock<IMaterialShareRepository>();
        var sut = new MaterialShareService(shares.Object, repo.Object, _user.Object, _limitLock.Object);

        await Should.ThrowAsync<ForbiddenException>(() => sut.CreateShareAsync(_materialId));
        shares.Verify(x => x.AddAsync(It.IsAny<MaterialShare>()), Times.Never);
    }

    [Fact]
    public async Task WithoutASourceKey_TheLockIsNeverAsked()
    {
        await SyncedContent.EnsureEditableAsync(_locks.Object, sourceKey: null, _materialId);

        _locks.Verify(x => x.IsMaterialLockedAsync(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task Unlocking_NeedsAConfirmation_AndIsForGood()
    {
        var material = LockedMaterial();
        var repo = new Mock<IMaterialRepository>();
        repo.Setup(x => x.GetByIdAsync(_materialId, _userId)).ReturnsAsync(material);
        var sut = new MaterialService(repo.Object, Mock.Of<IAssessmentRepository>(), _user.Object, _limitLock.Object);

        await Should.ThrowAsync<BadRequestException>(() => sut.UnlockAsync(_materialId, new MaterialUnlockDto()));
        material.LockedAt.ShouldNotBeNull();

        var unlocked = await sut.UnlockAsync(_materialId, new MaterialUnlockDto { Confirm = true });

        unlocked!.IsLocked.ShouldBeFalse();
        material.LockedAt.ShouldBeNull();
        material.UnlockedAt.ShouldNotBeNull();
        await Should.ThrowAsync<ConflictException>(() => sut.UnlockAsync(_materialId, new MaterialUnlockDto { Confirm = true }));
    }
}

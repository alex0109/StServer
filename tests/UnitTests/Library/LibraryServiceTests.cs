using Application.Constants;
using Application.Limits;
using Application.DTOs.Library;
using Application.Exceptions;
using Application.Interfaces;
using Application.Library;
using Application.Services;
using Domain.Entities;
using Domain.Utility.Library;
using Domain.Utility.Material;
using Moq;
using Domain.Utility.Subscription;
using Shouldly;

namespace UnitTests.Library;

public class LibraryServiceTests
{
    // A published material always has its language
    private static readonly LibraryLabelsDto German = new() { Language = "de" };

    private readonly Guid _author = Guid.NewGuid();
    private readonly Guid _reader = Guid.NewGuid();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly FakeLibraryRepository _library = new();
    private readonly Mock<IMaterialRepository> _materials = new();
    private readonly Mock<ILimitLock> _lock = new();
    private readonly Mock<IUserContext> _user = new();
    private readonly List<Material> _added = [];

    public LibraryServiceTests()
    {
        _lock.Setup(x => x.AcquireAsync(It.IsAny<LimitScope>(), It.IsAny<Guid>()))
            .ReturnsAsync(new Mock<ILimitLockScope>().Object);
        _materials.Setup(x => x.AddAsync(It.IsAny<Material>()))
            .Callback<Material>(m => _added.Add(m))
            .Returns(Task.CompletedTask);
    }

    private LibraryService AsUser(Guid userId)
    {
        _user.Setup(x => x.UserId).Returns(userId);
        _user.Setup(x => x.CurrentUserId).Returns(userId);
        return new LibraryService(_library, _materials.Object, _user.Object, _lock.Object, TimeProvider.System);
    }

    private LibraryAdminService AsAdmin()
    {
        var admin = new Mock<IUserContext>();
        admin.Setup(x => x.UserId).Returns(_admin);
        return new LibraryAdminService(_library, admin.Object, TimeProvider.System);
    }

    private Material AuthorMaterial()
    {
        var material = LibraryTestData.Material(_author);
        _library.Materials.Add(material);
        return material;
    }

    private async Task<LibraryItem> PublishedItemAsync()
    {
        var material = AuthorMaterial();
        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena",
        });
        await AsAdmin().ApproveAsync(request.Id, German);

        return _library.Items.Single();
    }

    private LibraryService OnPlan(Guid userId, SubscriptionTier tier)
    {
        var tiers = new Mock<ISubscriptionTierProvider>();
        tiers.Setup(x => x.GetTierAsync(userId)).ReturnsAsync(tier);
        _user.Setup(x => x.UserId).Returns(userId);
        _user.Setup(x => x.CurrentUserId).Returns(userId);
        return new LibraryService(_library, _materials.Object, _user.Object, _lock.Object, TimeProvider.System, tiers: tiers.Object);
    }

    [Fact]
    public async Task SendingToTheLibrary_IsPartOfPaidPlans()
    {
        var material = AuthorMaterial();
        var publish = new LibraryRequestCreateDto { Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena" };

        await Should.ThrowAsync<PlanRequiredException>(() => OnPlan(_author, SubscriptionTier.Free).CreateRequestAsync(publish));
        _library.Requests.ShouldBeEmpty();

        (await OnPlan(_author, SubscriptionTier.Plus).CreateRequestAsync(publish)).Status.ShouldBe(LibraryRequestStatus.Pending);
    }

    [Fact]
    public async Task TakingOnesMaterialOut_StaysOpenOnFree()
    {
        var item = await PublishedItemAsync();

        var removal = await OnPlan(_author, SubscriptionTier.Free).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Remove, LibraryItemId = item.Id,
        });

        removal.Type.ShouldBe(LibraryRequestType.Remove);
    }

    [Fact]
    public async Task Guest_ReadsPublishedItems_WithoutBeingAuthorOrOwner()
    {
        var item = await PublishedItemAsync();
        var guest = new Mock<IUserContext>();
        guest.Setup(x => x.CurrentUserId).Returns((Guid?)null);
        var sut = new LibraryService(_library, _materials.Object, guest.Object, _lock.Object, TimeProvider.System);

        var page = await sut.ListAsync(null, null, 1, 10);
        page.Items.ShouldContain(x => x.Id == item.Id);

        var read = await sut.GetAsync(item.Id);
        read.ShouldNotBeNull();
        read.IsMine.ShouldBeFalse();
        read.IsImported.ShouldBeFalse();
    }

    [Fact]
    public async Task PublishRequest_WaitsForReview_AndIsNotInTheLibraryYet()
    {
        var material = AuthorMaterial();

        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "  Olena   K.  ", Comment = "For biology class",
        });

        request.Status.ShouldBe(LibraryRequestStatus.Pending);
        request.AuthorNickname.ShouldBe("Olena K.");
        _library.Items.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a")]
    [InlineData("https://spam.example")]
    [InlineData("<script>")]
    public async Task PublishRequest_NeedsAProperNickname(string? nickname)
    {
        var material = AuthorMaterial();

        await Should.ThrowAsync<BadRequestException>(() => AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = nickname,
        }));
    }

    [Fact]
    public async Task PublishRequest_ForSomeoneElsesMaterial_IsNotFound()
    {
        var material = AuthorMaterial();

        await Should.ThrowAsync<KeyNotFoundException>(() => AsUser(_reader).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Thief",
        }));
    }

    [Fact]
    public async Task SameMaterialTwiceWhilePending_IsRejected()
    {
        var material = AuthorMaterial();
        var dto = new LibraryRequestCreateDto { Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena" };
        await AsUser(_author).CreateRequestAsync(dto);

        await Should.ThrowAsync<ConflictException>(() => AsUser(_author).CreateRequestAsync(dto));
    }

    [Fact]
    public async Task PendingRequestsPerAuthor_AreLimited()
    {
        for (var i = 0; i < LibraryRules.MaxPendingRequests; i++)
        {
            await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
            {
                Type = LibraryRequestType.Publish, MaterialId = AuthorMaterial().Id, AuthorNickname = "Olena",
            });
        }

        await Should.ThrowAsync<LimitExceededException>(() => AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = AuthorMaterial().Id, AuthorNickname = "Olena",
        }));
    }

    [Fact]
    public async Task MaterialImportedFromTheLibrary_CantBeSentBack()
    {
        var material = AuthorMaterial();
        material.ImportedFromLibraryItemId = Guid.NewGuid();

        await Should.ThrowAsync<BadRequestException>(() => AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena",
        }));
    }

    [Fact]
    public async Task Approval_PublishesTheSnapshotTakenAtSending()
    {
        var material = AuthorMaterial();
        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena",
        });

        // Changes after sending don't reach the library
        material.Title = "Changed later";
        await AsAdmin().ApproveAsync(request.Id, German);

        var item = _library.Items.Single();
        item.Title.ShouldBe("Photosynthesis");
        item.AuthorNickname.ShouldBe("Olena");
        item.Status.ShouldBe(LibraryItemStatus.Published);
        (item.NotesCount, item.QuestionsCount, item.DictionariesCount, item.WordsCount).ShouldBe((2, 2, 1, 2));
        _library.Requests.Single().Status.ShouldBe(LibraryRequestStatus.Approved);

        var view = await AsUser(_reader).GetAsync(item.Id);
        view.ShouldNotBeNull();
        view.IsMine.ShouldBeFalse();
        view.Content.Notes.Count.ShouldBe(2);
    }

    [Fact]
    public async Task HandledRequest_CantBeApprovedAgain()
    {
        var material = AuthorMaterial();
        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena",
        });
        await AsAdmin().RejectAsync(request.Id, LibraryRejectionReason.Title, "Not about studying");

        await Should.ThrowAsync<ConflictException>(() => AsAdmin().ApproveAsync(request.Id, German));
        _library.Items.ShouldBeEmpty();
        var mine = (await AsUser(_author).GetMyRequestsAsync()).Single();
        mine.RejectionReason.ShouldBe(LibraryRejectionReason.Title);
        mine.ReviewComment.ShouldBe("Not about studying");
    }

    [Fact]
    public async Task UnknownRejectionReason_IsRefused()
    {
        var material = AuthorMaterial();
        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena",
        });

        await Should.ThrowAsync<BadRequestException>(() => AsAdmin().RejectAsync(request.Id, (LibraryRejectionReason)42, null));
    }

    [Fact]
    public async Task UpdateRequest_ReplacesContentOnlyAfterApproval()
    {
        var item = await PublishedItemAsync();
        var newVersion = AuthorMaterial();
        newVersion.Title = "Photosynthesis, part 2";

        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Update, LibraryItemId = item.Id, MaterialId = newVersion.Id, AuthorNickname = "Olena",
        });

        (await AsUser(_author).GetAsync(item.Id))!.PendingRequest.ShouldBe(LibraryRequestType.Update);
        item.Title.ShouldBe("Photosynthesis");

        await AsAdmin().ApproveAsync(request.Id, German);

        item.Title.ShouldBe("Photosynthesis, part 2");
        item.Version.ShouldBe(2);
    }

    [Fact]
    public async Task OnlyTheAuthor_CanAskForChanges()
    {
        var item = await PublishedItemAsync();

        await Should.ThrowAsync<KeyNotFoundException>(() => AsUser(_reader).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Remove, LibraryItemId = item.Id,
        }));
    }

    [Fact]
    public async Task RemoveRequest_HidesTheMaterialAfterApproval()
    {
        var item = await PublishedItemAsync();
        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Remove, LibraryItemId = item.Id,
        });

        await AsAdmin().ApproveAsync(request.Id, German);

        item.Status.ShouldBe(LibraryItemStatus.Removed);
        (await AsUser(_reader).GetAsync(item.Id)).ShouldBeNull();
        (await AsUser(_reader).ImportAsync(item.Id)).ShouldBeNull();
    }

    [Fact]
    public async Task CancelledRequest_FreesThePlace()
    {
        var material = AuthorMaterial();
        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena",
        });

        (await AsUser(_reader).CancelRequestAsync(request.Id)).ShouldBeFalse();
        (await AsUser(_author).CancelRequestAsync(request.Id)).ShouldBeTrue();

        await Should.NotThrowAsync(() => AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Publish, MaterialId = material.Id, AuthorNickname = "Olena",
        }));
    }

    [Fact]
    public async Task Import_GivesTheReaderAnImportedCopy()
    {
        var item = await PublishedItemAsync();
        _materials.Setup(x => x.CountByUserIdAsync(_reader)).ReturnsAsync(0);

        var material = await AsUser(_reader).ImportAsync(item.Id);

        material.ShouldNotBeNull();
        material.IsImported.ShouldBeTrue();
        material.IsFromLibrary.ShouldBeTrue();
        _added.Single().UserId.ShouldBe(_reader);
        item.ImportsCount.ShouldBe(1);
    }

    [Fact]
    public async Task Start_MakesACopyOnce_ThenOpensIt()
    {
        var item = await PublishedItemAsync();

        var first = await AsUser(_reader).StartAsync(item.Id);
        first.ShouldNotBeNull();
        first.IsNew.ShouldBeTrue();
        first.MaterialId.ShouldBe(_added.Single().Id);

        // The copy is now among the reader's materials
        _library.Materials.Add(_added.Single());
        var second = await AsUser(_reader).StartAsync(item.Id);

        second.ShouldNotBeNull();
        second.IsNew.ShouldBeFalse();
        second.MaterialId.ShouldBe(first.MaterialId);
        _added.Count.ShouldBe(1);
        item.ImportsCount.ShouldBe(1);
    }

    [Fact]
    public async Task Start_ByTheAuthor_OpensTheirOwnMaterial()
    {
        var item = await PublishedItemAsync();

        var start = await AsUser(_author).StartAsync(item.Id);

        start.ShouldNotBeNull();
        start.IsNew.ShouldBeFalse();
        start.MaterialId.ShouldBe(item.SourceMaterialId!.Value);
        _added.ShouldBeEmpty();
    }

    [Fact]
    public async Task HasMaterial_IsWhatStartWouldOpen_NotWhoTheAuthorIs()
    {
        var item = await PublishedItemAsync();

        // The author still has the original they sent
        (await AsUser(_author).GetAsync(item.Id))!.HasMaterial.ShouldBeTrue();
        (await AsUser(_reader).GetAsync(item.Id))!.HasMaterial.ShouldBeFalse();

        // Without the original (deleted, or an admin's imported file) the author is offered a start like anyone else
        _library.Materials.RemoveAll(x => x.Id == item.SourceMaterialId);
        var author = (await AsUser(_author).GetAsync(item.Id))!;
        author.IsMine.ShouldBeTrue();
        author.HasMaterial.ShouldBeFalse();

        await AsUser(_reader).StartAsync(item.Id);
        _library.Materials.Add(_added.Single());
        (await AsUser(_reader).GetAsync(item.Id))!.HasMaterial.ShouldBeTrue();
    }

    [Fact]
    public async Task Start_RemovedItem_IsNotFound()
    {
        var item = await PublishedItemAsync();
        item.Status = LibraryItemStatus.Removed;

        (await AsUser(_reader).StartAsync(item.Id)).ShouldBeNull();
        _added.ShouldBeEmpty();
    }

    [Fact]
    public async Task Import_RespectsTheMaterialsLimit()
    {
        var item = await PublishedItemAsync();
        // Library copies have their own limit, apart from the user's own materials
        _materials.Setup(x => x.CountLibraryCopiesAsync(_reader)).ReturnsAsync(ContentLimitDefaults.Everyone.LibraryImports!.Value);

        await Should.ThrowAsync<LimitExceededException>(() => AsUser(_reader).ImportAsync(item.Id));
        item.ImportsCount.ShouldBe(0);
    }

    [Fact]
    public async Task OwnerPublishing_GoesStraightToTheLibrary()
    {
        var material = LibraryTestData.Material(_admin);
        _library.Materials.Add(material);

        var item = await AsAdmin().PublishAsync(new LibraryAdminPublishDto { MaterialId = material.Id, AuthorNickname = "Studytracker", Language = "de" });

        item.ShouldNotBeNull();
        _library.Items.Single().Status.ShouldBe(LibraryItemStatus.Published);
    }

    private static LibraryAdminImportDto ImportOf(string title, string questionTitle = "Question") => new()
    {
        AuthorNickname = "Studytracker",
        Language = "de",
        Snapshot = new LibrarySnapshot
        {
            Title = title,
            Type = MaterialType.practice,
            Questions =
            [
                new LibraryQuestionSnapshot
                {
                    Title = questionTitle,
                    Answer = "Answer",
                    QuestionType = Domain.Utility.Question.QuestionType.Open,
                    QuestionDifficulty = Domain.Utility.Question.QuestionDifficulty.Easy,
                },
            ],
        },
    };

    [Fact]
    public async Task Import_NewTitle_PublishesAtOnce()
    {
        var result = await AsAdmin().ImportAsync(ImportOf("German A1"));

        result.Created.ShouldBeTrue();
        result.Item.QuestionsCount.ShouldBe(1);

        var item = _library.Items.Single();
        item.Status.ShouldBe(LibraryItemStatus.Published);
        item.AuthorUserId.ShouldBe(_admin);
        item.AuthorNickname.ShouldBe("Studytracker");
        item.SourceMaterialId.ShouldBeNull();
    }

    [Fact]
    public async Task Import_SameTitle_UpdatesTheSameItem()
    {
        var first = await AsAdmin().ImportAsync(ImportOf("German A1", "Old"));
        _library.Items.Single().ImportsCount = 7;

        var second = await AsAdmin().ImportAsync(ImportOf("German A1", "New"));

        second.Created.ShouldBeFalse();
        second.Item.Id.ShouldBe(first.Item.Id);

        var item = _library.Items.Single();
        item.Version.ShouldBe(2);
        item.ImportsCount.ShouldBe(7);
        item.Snapshot.RootElement.GetRawText().ShouldContain("New");
    }

    [Fact]
    public async Task Import_ATitleOfAnotherAuthor_IsNotTouched()
    {
        var item = await PublishedItemAsync();

        var result = await AsAdmin().ImportAsync(ImportOf(item.Title));

        result.Created.ShouldBeTrue();
        _library.Items.Count.ShouldBe(2);
        item.Version.ShouldBe(1);
    }

    [Fact]
    public async Task Import_ARemovedTitle_PublishesAgainAsNew()
    {
        var first = await AsAdmin().ImportAsync(ImportOf("German A1"));
        await AsAdmin().RemoveItemAsync(first.Item.Id);

        var second = await AsAdmin().ImportAsync(ImportOf("German A1"));

        second.Created.ShouldBeTrue();
        second.Item.Id.ShouldNotBe(first.Item.Id);
    }

    [Fact]
    public async Task Archive_HidesFromTheLibraryAndComesBackAsItWas()
    {
        var item = await PublishedItemAsync();
        item.ImportsCount = 3;

        var archived = await AsAdmin().ArchiveItemAsync(item.Id);

        archived!.ArchivedAt.ShouldNotBeNull();
        item.Status.ShouldBe(LibraryItemStatus.Archived);
        (await AsUser(_reader).GetAsync(item.Id)).ShouldBeNull();
        (await AsUser(_reader).ImportAsync(item.Id)).ShouldBeNull();
        (await AsUser(_reader).ListAsync(null, null, 1, 24)).Total.ShouldBe(0);
        (await AsAdmin().ListItemsAsync(archived: true, null, 1, 24)).Items.Single().Id.ShouldBe(item.Id);
        (await AsAdmin().ListItemsAsync(archived: false, null, 1, 24)).Total.ShouldBe(0);

        var back = await AsAdmin().UnarchiveItemAsync(item.Id);

        back!.ArchivedAt.ShouldBeNull();
        item.Status.ShouldBe(LibraryItemStatus.Published);
        item.ImportsCount.ShouldBe(3);
        item.Version.ShouldBe(1);
        (await AsUser(_reader).GetAsync(item.Id)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Archive_KeepsServingCopiesAndGroups()
    {
        var item = await PublishedItemAsync();

        await AsAdmin().ArchiveItemAsync(item.Id);

        LibraryRules.IsServed(item).ShouldBeTrue();
        (await new Application.Sync.LibrarySnapshotSource(_library).LoadAsync(item.Id)).IsGone.ShouldBeFalse();
    }

    [Fact]
    public async Task Remove_WorksFromTheArchive()
    {
        var item = await PublishedItemAsync();
        await AsAdmin().ArchiveItemAsync(item.Id);

        (await AsAdmin().RemoveItemAsync(item.Id)).ShouldBeTrue();

        item.Status.ShouldBe(LibraryItemStatus.Removed);
        (await AsAdmin().UnarchiveItemAsync(item.Id)).ShouldBeNull();
        (await new Application.Sync.LibrarySnapshotSource(_library).LoadAsync(item.Id)).IsGone.ShouldBeTrue();
    }

    [Fact]
    public async Task Import_AnArchivedTitle_UpdatesItAndKeepsItArchived()
    {
        var first = await AsAdmin().ImportAsync(ImportOf("German A1", "Old"));
        await AsAdmin().ArchiveItemAsync(first.Item.Id);

        var second = await AsAdmin().ImportAsync(ImportOf("German A1", "New"));

        second.Created.ShouldBeFalse();
        second.Item.Id.ShouldBe(first.Item.Id);
        second.Item.ArchivedAt.ShouldNotBeNull();
        var item = _library.Items.Single();
        item.Status.ShouldBe(LibraryItemStatus.Archived);
        item.Version.ShouldBe(2);
    }

    [Fact]
    public async Task Archive_OnlyPublishedItems()
    {
        var item = await PublishedItemAsync();
        await AsAdmin().RemoveItemAsync(item.Id);

        (await AsAdmin().ArchiveItemAsync(item.Id)).ShouldBeNull();
        (await AsAdmin().ArchiveItemAsync(Guid.NewGuid())).ShouldBeNull();
        item.Status.ShouldBe(LibraryItemStatus.Removed);
    }

    [Fact]
    public async Task Import_BrokenMaterial_PublishesNothing()
    {
        await Should.ThrowAsync<BadRequestException>(() => AsAdmin().ImportAsync(ImportOf(new string('a', 71))));

        _library.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Import_BadNickname_IsRefused()
    {
        var dto = ImportOf("German A1");
        dto.AuthorNickname = "http://spam";

        await Should.ThrowAsync<BadRequestException>(() => AsAdmin().ImportAsync(dto));
    }

    [Fact]
    public async Task Approval_GivesEveryElementAKey()
    {
        var item = await PublishedItemAsync();

        LibrarySnapshotKeys.IsKeyed(LibrarySnapshotJson.FromDocument(item.Snapshot)).ShouldBeTrue();
    }

    [Fact]
    public async Task UpdateRequest_KeepsTheKeysOfRowsThatStayed()
    {
        var item = await PublishedItemAsync();
        var before = LibrarySnapshotJson.FromDocument(item.Snapshot);
        var material = _library.Materials.Single();
        material.Questions.First(x => x.QuestionType == Domain.Utility.Question.QuestionType.Open).Title = "What does it make? (edited)";

        var request = await AsUser(_author).CreateRequestAsync(new LibraryRequestCreateDto
        {
            Type = LibraryRequestType.Update, LibraryItemId = item.Id, MaterialId = material.Id, AuthorNickname = "Olena",
        });
        await AsAdmin().ApproveAsync(request.Id, German);

        var after = LibrarySnapshotJson.FromDocument(item.Snapshot);
        after.Questions.Select(x => x.SourceKey).ShouldBe(before.Questions.Select(x => x.SourceKey));
        after.Questions[0].Title.ShouldBe("What does it make? (edited)");
    }

    [Fact]
    public async Task Import_SameTitleWithoutKeys_KeepsTheKeyOfAnUnchangedQuestion()
    {
        await AsAdmin().ImportAsync(ImportOf("German A1", "Same"));
        var key = LibrarySnapshotJson.FromDocument(_library.Items.Single().Snapshot).Questions[0].SourceKey;

        var result = await AsAdmin().ImportAsync(ImportOf("German A1", "Same"));

        LibrarySnapshotJson.FromDocument(_library.Items.Single().Snapshot).Questions[0].SourceKey.ShouldBe(key);
        result.Keys!.Carried.ShouldBe(1);
    }

    [Fact]
    public async Task Import_WithAnUnclearMatch_IsRefused_AndThePreviewShowsIt()
    {
        var twins = ImportOf("German A1", "Same");
        twins.Snapshot.Questions.Add(ImportOf("German A1", "Same").Snapshot.Questions[0]);
        await AsAdmin().ImportAsync(twins);
        var stored = _library.Items.Single().Snapshot;

        var again = ImportOf("German A1", "Same");
        again.Snapshot.Questions.Add(ImportOf("German A1", "Same").Snapshot.Questions[0]);

        var preview = await AsAdmin().PreviewImportAsync(again);
        preview.Created.ShouldBeFalse();
        preview.Keys.Ambiguous.Count.ShouldBe(2);

        await Should.ThrowAsync<ConflictException>(() => AsAdmin().ImportAsync(again));
        _library.Items.Single().Snapshot.ShouldBeSameAs(stored);
        _library.Items.Single().Version.ShouldBe(1);
    }

    [Fact]
    public async Task AssignKeys_DryRunChangesNothing_ThenKeysFollowTheAuthorsRows()
    {
        var item = await PublishedItemAsync();
        var material = _library.Materials.Single();
        // A snapshot from before keys
        var old = LibrarySnapshotJson.FromDocument(item.Snapshot);
        foreach (var note in old.Notes) note.SourceKey = null;
        foreach (var dictionary in old.Dictionaries)
        {
            dictionary.SourceKey = null;
            foreach (var entry in dictionary.Entries) entry.SourceKey = null;
        }
        foreach (var question in old.Questions)
        {
            question.SourceKey = null;
            foreach (var option in question.Options) option.SourceKey = null;
        }
        item.Snapshot = LibrarySnapshotJson.ToDocument(old);
        var stored = item.Snapshot;

        var dryRun = await AsAdmin().AssignKeysAsync(dryRun: true);

        item.Snapshot.ShouldBeSameAs(stored);
        dryRun.Keyed.ShouldBe(1);
        dryRun.New.ShouldBe(0);
        dryRun.Details.Single().HasAuthorMaterial.ShouldBeTrue();

        var run = await AsAdmin().AssignKeysAsync(dryRun: false);

        var keyed = LibrarySnapshotJson.FromDocument(item.Snapshot);
        LibrarySnapshotKeys.IsKeyed(keyed).ShouldBeTrue();
        keyed.Questions[0].SourceKey.ShouldBe(SourceKeys.FromOrigin(material.Questions.First().Id));
        run.FromAuthor.ShouldBe(dryRun.FromAuthor);
        item.Version.ShouldBe(1);

        var again = await AsAdmin().AssignKeysAsync(dryRun: false);
        again.AlreadyKeyed.ShouldBe(1);
        again.Keyed.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReaderCopy_FollowsTheItem_AndIsLockedOnlyWhenSwitchedOn(bool lockNewCopies)
    {
        var item = await PublishedItemAsync();
        _materials.Setup(x => x.CountByUserIdAsync(_reader)).ReturnsAsync(0);
        _user.Setup(x => x.UserId).Returns(_reader);
        var sut = new LibraryService(_library, _materials.Object, _user.Object, _lock.Object, TimeProvider.System,
            copySync: new Application.Sync.CopySyncOptions { LockNewCopies = lockNewCopies });

        await sut.ImportAsync(item.Id);

        var copy = _added.Single();
        copy.SyncSourceId.ShouldBe(item.Id);
        copy.SyncedVersion.ShouldBe(item.Version);
        (copy.LockedAt is not null).ShouldBe(lockNewCopies);
        copy.Questions.ShouldAllBe(x => x.SourceKey != null);
    }

    private sealed class FakeLibraryRepository : ILibraryRepository
    {
        public List<Material> Materials { get; } = [];
        public List<LibraryItem> Items { get; } = [];
        public List<LibraryRequest> Requests { get; } = [];

        public Task<Material?> GetMaterialForSnapshotAsync(Guid materialId, Guid userId) =>
            Task.FromResult(Materials.FirstOrDefault(x => x.Id == materialId && x.UserId == userId));

        public Task<(List<LibraryItemSummaryDto> Items, int Total)> ListPublishedAsync(
        Guid? userId, string? search, MaterialType? type, int skip, int take, string? language = null)
        {
            var items = Items.Where(x => x.Status == LibraryItemStatus.Published && (language == null || x.Language == language))
                .Select(x => LibraryRules.ToSummaryDto(x, userId, false)).ToList();
            return Task.FromResult((items.Skip(skip).Take(take).ToList(), items.Count));
        }

        public Task<LibraryItem?> GetItemAsync(Guid itemId) => Task.FromResult(Items.FirstOrDefault(x => x.Id == itemId));

        public Task<List<LibraryCopyStatsDto>> GetCopyStatsAsync() => Task.FromResult(new List<LibraryCopyStatsDto>());

        public Task<List<Guid>> GetPublishedItemIdsAsync() =>
            Task.FromResult(Items.Where(x => x.Status == LibraryItemStatus.Published).Select(x => x.Id).ToList());

        public Task<(List<LibraryItemSummaryDto> Items, int Total)> ListForAdminAsync(
            Guid userId, LibraryItemStatus status, string? search, int skip, int take)
        {
            var items = Items.Where(x => x.Status == status).Select(x => LibraryRules.ToSummaryDto(x, userId, false)).ToList();
            return Task.FromResult((items.Skip(skip).Take(take).ToList(), items.Count));
        }

        public Task<LibraryItem?> GetOwnItemAsync(Guid authorUserId, string title) =>
            Task.FromResult(Items
                .Where(x => x.AuthorUserId == authorUserId && x.Title == title
                            && x.Status is LibraryItemStatus.Published or LibraryItemStatus.Archived)
                .OrderBy(x => x.Status == LibraryItemStatus.Published ? 0 : 1)
                .FirstOrDefault());

        public Task<bool> HasImportedAsync(Guid itemId, Guid userId) => Task.FromResult(false);

        public Task<Guid?> FindCopyAsync(Guid itemId, Guid userId, Guid? sourceMaterialId) =>
            Task.FromResult(Materials
                .Where(m => m.UserId == userId && (m.Id == sourceMaterialId || m.ImportedFromLibraryItemId == itemId))
                .OrderBy(m => m.Id == sourceMaterialId ? 0 : 1)
                .ThenByDescending(m => m.CreatedAt)
                .Select(m => (Guid?)m.Id)
                .FirstOrDefault());

        public Task AddItemAsync(LibraryItem item)
        {
            Items.Add(item);
            return Task.CompletedTask;
        }

        public Task AddRequestAsync(LibraryRequest request)
        {
            Requests.Add(request);
            return Task.CompletedTask;
        }

        public Task<LibraryRequest?> GetRequestAsync(Guid requestId) =>
            Task.FromResult(Requests.FirstOrDefault(x => x.Id == requestId));

        public Task<List<LibraryRequestDto>> GetUserRequestsAsync(Guid userId, int take) =>
            Task.FromResult(Requests.Where(x => x.UserId == userId).Select(LibraryRules.ToDto).ToList());

        public Task<List<LibraryRequestDetailsDto>> GetRequestsAsync(LibraryRequestStatus? status, int take) =>
            Task.FromResult(new List<LibraryRequestDetailsDto>());

        public Task<int> CountPendingAsync(Guid userId) =>
            Task.FromResult(Requests.Count(x => x.UserId == userId && x.Status == LibraryRequestStatus.Pending));

        public Task<bool> HasPendingForMaterialAsync(Guid materialId) =>
            Task.FromResult(Requests.Any(x => x.MaterialId == materialId && x.Status == LibraryRequestStatus.Pending && x.Type != LibraryRequestType.Remove));

        public Task<LibraryRequestType?> GetPendingTypeForItemAsync(Guid itemId) =>
            Task.FromResult(Requests.Where(x => x.LibraryItemId == itemId && x.Status == LibraryRequestStatus.Pending)
                .Select(x => (LibraryRequestType?)x.Type).FirstOrDefault());

        public Task SaveChangesAsync() => Task.CompletedTask;
    }
}

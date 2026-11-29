using System.Text.Json;
using Application.Ai;
using Application.Ai.Prompts;
using Application.Constants;
using Application.DTOs.Ai;
using Application.DTOs.Dictionary;
using Application.DTOs.Flashcard;
using Application.DTOs.Material;
using Application.DTOs.Note;
using Application.DTOs.Question;
using Application.DTOs.Result;
using Application.DTOs.RichTextDocument;
using Application.Evaluators;
using Application.Interfaces;
using Application.MaterialHistory;
using Application.Review;
using Application.Schedulers;
using Application.Services;
using Application.Services.Ai;
using Domain.Entities;
using Domain.Utility.Activity;
using Domain.Utility.Attempt;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Domain.Utility.Question;
using Domain.Utility.Result;
using Domain.Utility.Review;
using Moq;
using Shouldly;
using UnitTests.Ai;

namespace UnitTests.MaterialHistory;

// Every action that is history records exactly one event, with the material it belongs to
public class ActivityEmitterTests
{
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _materialId = Guid.NewGuid();
    private readonly Mock<IUserContext> _user = new();
    private readonly Mock<IMaterialActivityRecorder> _activity = new();
    private readonly List<MaterialActivityEvent> _recorded = [];

    public ActivityEmitterTests()
    {
        _user.Setup(x => x.UserId).Returns(_userId);
        _activity.Setup(x => x.Record(It.IsAny<MaterialActivityEvent>()))
            .Callback<MaterialActivityEvent>(_recorded.Add);
    }

    private static Mock<ILimitLock> LimitLock()
    {
        var limitLock = new Mock<ILimitLock>();
        limitLock.Setup(x => x.AcquireAsync(It.IsAny<LimitScope>(), It.IsAny<Guid>()))
            .ReturnsAsync(new Mock<ILimitLockScope>().Object);
        return limitLock;
    }

    // ---- Attempts

    private (AttemptService Sut, Mock<IAttemptRepository> Repo, Attempt Attempt, Question Question) AttemptSetup()
    {
        var repo = new Mock<IAttemptRepository>();
        var questions = new Mock<IQuestionRepository>();
        var optionId = Guid.NewGuid();
        var attempt = new Attempt
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            AssessmentId = Guid.NewGuid(),
            Assessment = new Assessment { MaterialId = _materialId },
            AttemptStatus = AttemptStatus.InProgress,
            StartedAt = DateTime.UtcNow.AddMinutes(-2),
        };
        var question = new Question
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            MaterialId = _materialId,
            QuestionType = QuestionType.Options,
            QuestionDifficulty = QuestionDifficulty.Hard,
            Options = [new Option { Id = optionId, Name = "Right", IsCorrect = true }],
            Title = "Q",
            CreatedAt = DateTime.UtcNow,
        };
        repo.Setup(x => x.GetFullAttemptByIdAsync(attempt.Id, _userId)).ReturnsAsync(attempt);
        repo.Setup(x => x.AddResultAsync(It.IsAny<Result>())).Callback<Result>(attempt.Results.Add);
        questions.Setup(x => x.GetByIdQuestionAsync(_materialId, question.Id, _userId)).ReturnsAsync(question);

        var evaluation = new Mock<IAnswerEvaluationService>();
        evaluation.Setup(x => x.EvaluateOptions(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<Guid>?>()))
            .Returns((IReadOnlyCollection<Guid> correct, IReadOnlyCollection<Guid>? chosen) =>
                new AnswerEvaluationService(Mock.Of<IAnswerNormalizer>(), []).EvaluateOptions(correct, chosen));

        var sut = new AttemptService(repo.Object, questions.Object, Mock.Of<IAssessmentRepository>(), _user.Object,
            evaluation.Object, Mock.Of<IAttemptScoringService>(), new ConfidenceReviewRatingResolver(),
            activity: _activity.Object);

        return (sut, repo, attempt, question);
    }

    [Fact]
    public async Task AttemptAnswer_RecordsOnce_AndAChangedAnswerAddsNothing()
    {
        var (sut, _, attempt, question) = AttemptSetup();
        var right = question.Options.Single().Id;

        await sut.AnswerQuestion(attempt.Id, new ResultRequestDto { QuestionId = question.Id, UserAnswerOptionIds = [right] });
        await sut.AnswerQuestion(attempt.Id, new ResultRequestDto { QuestionId = question.Id, UserAnswerOptionIds = [] });

        var activity = _recorded.ShouldHaveSingleItem();
        activity.Type.ShouldBe(MaterialActivityType.QuestionAnswered);
        activity.MaterialId.ShouldBe(_materialId);
        activity.DedupeKey.ShouldBe(MaterialActivities.AnswerKey(attempt.Results.Single().Id));
        var payload = MaterialActivities.Read<AnswerPayload>(activity)!;
        payload.Correct.ShouldBeTrue();
        payload.Weight.ShouldBe(3);
        payload.ContainerStartedAt.ShouldBe(attempt.StartedAt);
    }

    [Fact]
    public async Task AttemptAnswer_ToAQuestionTheAttemptDidNotDraw_RecordsNothing()
    {
        var (sut, _, attempt, question) = AttemptSetup();
        attempt.QuestionIds = [Guid.NewGuid()];

        await sut.AnswerQuestion(attempt.Id, new ResultRequestDto { QuestionId = question.Id, UserAnswerOptionIds = [] });

        _recorded.ShouldBeEmpty();
    }

    // ---- Today questions

    [Fact]
    public async Task TodayQuestion_RecordsOnce_WithTheGradeAndTheCardAfterIt()
    {
        var now = new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
        var sessionId = Guid.NewGuid();
        var repo = new Mock<IReviewRepository>();
        var reviews = new Mock<IQuestionReviewService>();
        var evaluation = new Mock<IAnswerEvaluationService>();
        var question = new Question
        {
            Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "Capital?", Answer = "Oslo",
            QuestionType = QuestionType.Open, CreatedAt = now,
        };
        repo.Setup(x => x.GetSessionAsync(sessionId, _userId))
            .ReturnsAsync(new QuestionReviewSession { Id = sessionId, UserId = _userId, StartedAt = now.AddMinutes(-4) });
        repo.Setup(x => x.GetQuestionAsync(question.Id, _userId)).ReturnsAsync(question);
        evaluation.Setup(x => x.EvaluateAnswerAsync(question.Title, "Oslo", "oslo", default))
            .ReturnsAsync(new AnswerEvaluationResult { IsCorrect = true, Score = 100, Method = EvaluationMethod.Exact });
        reviews.Setup(x => x.ReviewInSessionAsync(question, sessionId, ReviewRating.Good))
            .ReturnsAsync(new QuestionProgress
            {
                QuestionId = question.Id, State = FlashcardState.Review, Stability = 3.1, LastReviewAt = now, CreatedAt = now,
            });
        var time = new Mock<TimeProvider>();
        time.Setup(x => x.GetUtcNow()).Returns(new DateTimeOffset(now));

        var sut = new ReviewService(repo.Object, Mock.Of<IStatisticsRepository>(), Mock.Of<IFlashcardService>(), reviews.Object,
            evaluation.Object, new ConfidenceReviewRatingResolver(), Mock.Of<IUserTimeZoneProvider>(), _user.Object,
            new ReviewOptions(), time.Object, activity: _activity.Object);

        await sut.AnswerQuestionAsync(sessionId, new ResultRequestDto { QuestionId = question.Id, UserAnswer = "oslo" });

        var activity = _recorded.ShouldHaveSingleItem();
        activity.Type.ShouldBe(MaterialActivityType.QuestionReviewed);
        activity.OccurredAt.ShouldBe(now);
        activity.DedupeKey.ShouldBe(MaterialActivities.TodayQuestionKey(sessionId, question.Id));
        MaterialActivities.Read<ReviewPayload>(activity).ShouldBe(new ReviewPayload(
            question.Id, true, 100, ReviewRating.Good, FlashcardState.Review, 3.1, now.AddMinutes(-4)));
    }

    // ---- Flashcards

    private (FlashcardService Sut, Mock<IFlashcardRepository> Repo, FlashcardSession Session, DictionaryEntry Entry) FlashcardSetup()
    {
        var repo = new Mock<IFlashcardRepository>();
        var dictionary = new Dictionary { Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "Ord", CreatedAt = DateTime.UtcNow };
        var entry = new DictionaryEntry
        {
            Id = Guid.NewGuid(), DictionaryId = dictionary.Id, Dictionary = dictionary, Term = "hund", Translation = "dog",
            CreatedAt = DateTime.UtcNow,
        };
        // A "Today" session: no dictionary of its own, the material comes from the word
        var session = new FlashcardSession
        {
            Id = Guid.NewGuid(), UserId = _userId, Scope = FlashcardSessionScope.Today, StartedAt = DateTime.UtcNow.AddMinutes(-1),
        };
        repo.Setup(x => x.GetSessionAsync(session.Id, _userId)).ReturnsAsync(session);
        repo.Setup(x => x.GetEntryWithProgressAsync(entry.Id, _userId)).ReturnsAsync(entry);

        var sut = new FlashcardService(
            repo.Object,
            new FlashcardSchedulerProvider([new BasicFlashcardScheduler()], new FlashcardSchedulerOptions { Algorithm = FlashcardAlgorithm.Basic }),
            Mock.Of<IFlashcardProgressRebuilder>(),
            _user.Object,
            activity: _activity.Object);

        return (sut, repo, session, entry);
    }

    [Fact]
    public async Task FlashcardReview_RecordsOnce_ForTheWordsMaterial()
    {
        var (sut, _, session, entry) = FlashcardSetup();
        var dto = new FlashcardReviewCreateDto { Id = Guid.NewGuid(), EntryId = entry.Id, Rating = ReviewRating.Good };

        await sut.AddReviewAsync(session.Id, dto);

        var activity = _recorded.ShouldHaveSingleItem();
        activity.Type.ShouldBe(MaterialActivityType.FlashcardReviewed);
        activity.MaterialId.ShouldBe(_materialId);
        activity.DedupeKey.ShouldBe(MaterialActivities.FlashcardKey(dto.Id));
        var payload = MaterialActivities.Read<ReviewPayload>(activity)!;
        payload.ItemId.ShouldBe(entry.Id);
        // A new card answered Good graduates at once with the basic scheduler
        payload.StateAfter.ShouldBe(FlashcardState.Review);
        payload.ContainerStartedAt.ShouldBe(session.StartedAt);
    }

    [Fact]
    public async Task FlashcardReview_RetriedRequest_RecordsNothing()
    {
        var (sut, repo, session, entry) = FlashcardSetup();
        var existing = new FlashcardReview
        {
            Id = Guid.NewGuid(), UserId = _userId, SessionId = session.Id, EntryId = entry.Id, Rating = ReviewRating.Good,
            ReviewedAt = DateTime.UtcNow,
        };
        repo.Setup(x => x.GetReviewAsync(existing.Id, _userId)).ReturnsAsync(existing);

        await sut.AddReviewAsync(session.Id, new FlashcardReviewCreateDto { Id = existing.Id, EntryId = entry.Id, Rating = ReviewRating.Good });

        _recorded.ShouldBeEmpty();
    }

    [Fact]
    public async Task FlashcardUndo_ForgetsItsEvent_BeforeTheSave()
    {
        var (sut, repo, session, entry) = FlashcardSetup();
        var review = new FlashcardReview
        {
            Id = Guid.NewGuid(), UserId = _userId, SessionId = session.Id, EntryId = entry.Id, Rating = ReviewRating.Good,
            ReviewedAt = DateTime.UtcNow, PrevState = FlashcardState.New,
        };
        repo.Setup(x => x.GetReviewAsync(review.Id, _userId)).ReturnsAsync(review);
        repo.Setup(x => x.HasLaterReviewAsync(review)).ReturnsAsync(false);
        var order = new List<string>();
        _activity.Setup(x => x.ForgetAsync(It.IsAny<string>())).Callback(() => order.Add("forget")).Returns(Task.CompletedTask);
        repo.Setup(x => x.SaveChangesAsync()).Callback(() => order.Add("save")).Returns(Task.CompletedTask);

        (await sut.UndoReviewAsync(session.Id, review.Id)).ShouldBeTrue();

        _activity.Verify(x => x.ForgetAsync(MaterialActivities.FlashcardKey(review.Id)), Times.Once);
        order.ShouldBe(["forget", "save"]);
    }

    // ---- Words

    [Fact]
    public async Task WordAddedByHand_RecordsOnce()
    {
        var repo = new Mock<IDictionaryRepository>();
        var dictionary = new Dictionary { Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "Ord", CreatedAt = DateTime.UtcNow };
        repo.Setup(x => x.GetByIdAsync(dictionary.Id, _userId)).ReturnsAsync(dictionary);
        var sut = new DictionaryService(repo.Object, Mock.Of<IMaterialRepository>(), _user.Object, LimitLock().Object,
            activity: _activity.Object);

        var entry = await sut.CreateEntryAsync(dictionary.Id, new DictionaryEntryCreateDto { Term = "katt", Translation = "cat" });

        var activity = _recorded.ShouldHaveSingleItem();
        activity.Type.ShouldBe(MaterialActivityType.WordAdded);
        activity.MaterialId.ShouldBe(_materialId);
        activity.DedupeKey.ShouldBe(MaterialActivities.WordKey(entry!.Id));
    }

    [Fact]
    public async Task WordsGeneratedByAi_RecordOneEventEach()
    {
        const string answer = """
            {"entries": [
              {"term": "hus", "translation": "house"},
              {"term": "bil", "translation": "car"}
            ]}
            """;
        var repo = new Mock<IDictionaryRepository>();
        var materials = new Mock<IMaterialRepository>();
        var dictionary = new Dictionary { Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "Ord", CreatedAt = DateTime.UtcNow };
        repo.Setup(x => x.GetByIdAsync(dictionary.Id, _userId)).ReturnsAsync(dictionary);
        materials.Setup(x => x.GetByIdAsync(_materialId, _userId)).ReturnsAsync(new Material
        {
            Id = _materialId, UserId = _userId, Title = "Norsk", Type = MaterialType.article, Status = MaterialStatus.tolearn,
            IsActive = true, CreatedAt = DateTime.UtcNow, Content = Text(string.Join(' ', Enumerable.Repeat("Huset og bilen står ute i hagen om kvelden.", 10))),
        });
        var ai = new Mock<IAiService>();
        ai.Setup(x => x.RunAsync(It.IsAny<IAiPrompt<IReadOnlyList<GeneratedEntry>>>(),
                It.IsAny<Func<IReadOnlyList<GeneratedEntry>, bool>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IAiPrompt<IReadOnlyList<GeneratedEntry>> prompt, Func<IReadOnlyList<GeneratedEntry>, bool> _,
                    string _, CancellationToken _) =>
                new AiResult<IReadOnlyList<GeneratedEntry>>(prompt.Parse(answer), FakeAiProvider.Completion("A", answer)));
        var sut = new DictionaryGenerationService(repo.Object, materials.Object, Mock.Of<INoteRepository>(), ai.Object,
            _user.Object, LimitLock().Object, activity: _activity.Object);

        var entries = await sut.GenerateAsync(dictionary.Id, new DictionaryEntriesGenerateDto { Count = 2, Language = "English" }, TestContext.Current.CancellationToken);

        entries.ShouldNotBeNull();
        _recorded.Count.ShouldBe(entries.Count);
        _recorded.ShouldAllBe(x => x.Type == MaterialActivityType.WordAdded && x.MaterialId == _materialId);
        _recorded.Select(x => x.DedupeKey).ShouldBe(entries.Select(x => MaterialActivities.WordKey(x.Id)));
    }

    // ---- Notes and essays

    [Fact]
    public async Task NoteCreated_RecordsOnce()
    {
        var notes = new Mock<INoteRepository>();
        notes.Setup(x => x.MaterialExistsAsync(_materialId, _userId)).ReturnsAsync(true);
        var sut = new NoteService(notes.Object, _user.Object, LimitLock().Object, activity: _activity.Object);

        var note = await sut.CreateAsync(_materialId, new NoteCreateDto { Title = "Essay", Type = NoteType.essay });

        var activity = _recorded.ShouldHaveSingleItem();
        activity.Type.ShouldBe(MaterialActivityType.NoteCreated);
        activity.DedupeKey.ShouldBe(MaterialActivities.NoteKey(note!.Id));
        MaterialActivities.Read<NotePayload>(activity)!.NoteType.ShouldBe(NoteType.essay);
    }

    [Fact]
    public async Task NoteCreation_RefusedByALimit_RecordsNothing()
    {
        var notes = new Mock<INoteRepository>();
        notes.Setup(x => x.MaterialExistsAsync(_materialId, _userId)).ReturnsAsync(true);
        notes.Setup(x => x.SummaryExistsAsync(_materialId)).ReturnsAsync(true);
        var sut = new NoteService(notes.Object, _user.Object, LimitLock().Object, activity: _activity.Object);

        await Should.ThrowAsync<Application.Exceptions.ConflictException>(
            () => sut.CreateAsync(_materialId, new NoteCreateDto { Title = "Summary", Type = NoteType.summary }));

        _recorded.ShouldBeEmpty();
    }

    [Fact]
    public async Task EssayCheck_RecordsOnce_KeyedByTheStoredCheckTime()
    {
        const string answer = """
            {
              "taskResponse": {"score": 70, "comment": "Ok."},
              "coherence": {"score": 70, "comment": "Ok."},
              "vocabulary": {"score": 70, "comment": "Ok."},
              "grammar": {"score": 70, "comment": "Ok."},
              "strengths": [], "improvements": [],
              "corrections": [{"original": "alot", "correction": "a lot", "explanation": "Two words.", "category": "spelling"}]
            }
            """;
        var notes = new Mock<INoteRepository>();
        var note = new Note
        {
            Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "City", Type = NoteType.essay,
            TextContent = Text(string.Join(' ', Enumerable.Repeat("Cities grow fast and people move.", 8))),
        };
        notes.Setup(x => x.GetByIdAsync(note.Id, _materialId, _userId)).ReturnsAsync(note);
        var ai = new Mock<IAiService>();
        ai.Setup(x => x.RunAsync(It.IsAny<IAiPrompt<EssayReviewDraft>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IAiPrompt<EssayReviewDraft> prompt, CancellationToken _) =>
                new AiResult<EssayReviewDraft>(prompt.Parse(answer), FakeAiProvider.Completion("A", answer)));
        var time = new Mock<TimeProvider>();
        time.Setup(x => x.GetUtcNow()).Returns(new DateTimeOffset(2026, 11, 28, 9, 30, 0, TimeSpan.Zero));
        var sut = new EssayReviewService(notes.Object, ai.Object, _user.Object, time.Object, activity: _activity.Object);

        await sut.ReviewAsync(_materialId, note.Id, TestContext.Current.CancellationToken);

        var activity = _recorded.ShouldHaveSingleItem();
        activity.Type.ShouldBe(MaterialActivityType.EssayChecked);
        var stored = note.EssayReview!.RootElement.GetProperty("checkedAt").GetString()!;
        activity.DedupeKey.ShouldBe(MaterialActivities.EssayKey(note.Id, stored));
        MaterialActivities.Read<EssayPayload>(activity).ShouldBe(new EssayPayload(note.Id, 70, 48, 1, null));
    }

    // ---- Material status

    [Theory]
    [InlineData(MaterialStatus.inprocess, MaterialStatus.finished, true)]
    [InlineData(MaterialStatus.tolearn, MaterialStatus.inprocess, false)]
    public async Task MaterialStatus_OnlyFinishingIsRecorded(MaterialStatus from, MaterialStatus to, bool recorded)
    {
        var repo = new Mock<IMaterialRepository>();
        var material = new Material
        {
            Id = _materialId, UserId = _userId, Title = "Norsk", Type = MaterialType.course, Status = from, IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        repo.Setup(x => x.GetByIdAsync(_materialId, _userId)).ReturnsAsync(material);
        var sut = new MaterialService(repo.Object, Mock.Of<IAssessmentRepository>(), _user.Object, LimitLock().Object,
            activity: _activity.Object);

        await sut.UpdateAsync(_materialId, new MaterialUpdateDto { Status = to });

        if (recorded)
        {
            var activity = _recorded.ShouldHaveSingleItem();
            activity.Type.ShouldBe(MaterialActivityType.MaterialCompleted);
            activity.DedupeKey.ShouldBe(MaterialActivities.StatusKey(_materialId, material.Version));
        }
        else
        {
            _recorded.ShouldBeEmpty();
        }
    }

    private static JsonDocument Text(string text) => JsonSerializer.SerializeToDocument(new RichTextDocument
    {
        Content = [new Node { Type = "paragraph", Content = [new Node { Type = "text", Text = text }] }],
    });
}

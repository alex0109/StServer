using Application.MaterialHistory;
using Domain.Entities;
using Domain.Utility.Activity;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Domain.Utility.Review;
using Shouldly;

namespace UnitTests.MaterialHistory;

public class MaterialActivitiesTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _materialId = Guid.NewGuid();

    [Fact]
    public void Answered_KeepsTheGradeAndWhenTheAttemptStarted()
    {
        var attempt = new Attempt { Id = Guid.NewGuid(), UserId = _userId, StartedAt = Now.AddMinutes(-3) };
        var result = new Result
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            AttemptId = attempt.Id,
            QuestionId = Guid.NewGuid(),
            IsCorrect = true,
            Score = 85,
            Weight = 3,
            Rating = ReviewRating.Good,
            AnsweredAt = Now,
        };

        var activity = MaterialActivities.Answered(_materialId, attempt, result);

        activity.Type.ShouldBe(MaterialActivityType.QuestionAnswered);
        activity.MaterialId.ShouldBe(_materialId);
        activity.UserId.ShouldBe(_userId);
        activity.OccurredAt.ShouldBe(Now);
        activity.DedupeKey.ShouldBe($"res:{result.Id}");
        activity.IsBackfilled.ShouldBeFalse();

        var payload = MaterialActivities.Read<AnswerPayload>(activity)!;
        payload.ShouldBe(new AnswerPayload(result.QuestionId, true, 85, 3, ReviewRating.Good, Now.AddMinutes(-3)));
    }

    [Fact]
    public void Payload_UsesTheNamesAndNumbersTheBackfillWrites()
    {
        var review = new FlashcardReview
        {
            Id = Guid.NewGuid(), UserId = _userId, EntryId = Guid.NewGuid(), Rating = ReviewRating.Easy, ReviewedAt = Now,
        };
        var session = new FlashcardSession { Id = Guid.NewGuid(), UserId = _userId, StartedAt = Now.AddMinutes(-1) };
        var after = new DictionaryEntryProgress { State = FlashcardState.Review, Stability = 12.5, CreatedAt = Now };

        var root = MaterialActivities.Flashcard(_materialId, review, session, after).Payload!.RootElement;

        // The SQL backfill builds these exact keys with enums as numbers
        root.GetProperty("itemId").GetGuid().ShouldBe(review.EntryId);
        root.GetProperty("correct").GetBoolean().ShouldBeTrue();
        root.GetProperty("rating").GetInt32().ShouldBe(4);
        root.GetProperty("stateAfter").GetInt32().ShouldBe(2);
        root.GetProperty("stabilityAfter").GetDouble().ShouldBe(12.5);
        root.GetProperty("containerStartedAt").GetDateTime().ShouldBe(Now.AddMinutes(-1));
    }

    [Theory]
    [InlineData(ReviewRating.Again, false)]
    [InlineData(ReviewRating.Hard, false)]
    [InlineData(ReviewRating.Good, true)]
    [InlineData(ReviewRating.Easy, true)]
    public void Flashcard_IsCorrectWhenRemembered(ReviewRating rating, bool correct)
    {
        var review = new FlashcardReview { Id = Guid.NewGuid(), UserId = _userId, EntryId = Guid.NewGuid(), Rating = rating, ReviewedAt = Now };
        var session = new FlashcardSession { Id = Guid.NewGuid(), UserId = _userId, StartedAt = Now };

        var activity = MaterialActivities.Flashcard(_materialId, review, session, new DictionaryEntryProgress { CreatedAt = Now });

        MaterialActivities.Read<ReviewPayload>(activity)!.Correct.ShouldBe(correct);
        activity.DedupeKey.ShouldBe($"fr:{review.Id}");
    }

    [Fact]
    public void TodayQuestion_IsKeyedBySessionAndQuestion_LikeItsUniqueIndex()
    {
        var question = new Question { Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "Q", CreatedAt = Now };
        var session = new QuestionReviewSession { Id = Guid.NewGuid(), UserId = _userId, StartedAt = Now };
        var after = new QuestionProgress { State = FlashcardState.Learning, Stability = 0.4, CreatedAt = Now };

        var activity = MaterialActivities.TodayQuestion(question, session, false, 0, ReviewRating.Again, after, Now);

        activity.Type.ShouldBe(MaterialActivityType.QuestionReviewed);
        activity.MaterialId.ShouldBe(_materialId);
        activity.DedupeKey.ShouldBe($"qrs:{session.Id}:{question.Id}");
        MaterialActivities.Read<ReviewPayload>(activity)!.StateAfter.ShouldBe(FlashcardState.Learning);
    }

    [Fact]
    public void NoteAndWord_KeepTheirIdsOnly()
    {
        var note = new Note { Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "T", Type = NoteType.essay, CreatedAt = Now };
        var entry = new DictionaryEntry { Id = Guid.NewGuid(), Term = "hund", Translation = "dog", CreatedAt = Now };

        MaterialActivities.Read<NotePayload>(MaterialActivities.NoteCreated(note))
            .ShouldBe(new NotePayload(note.Id, NoteType.essay));
        var word = MaterialActivities.WordAdded(_userId, _materialId, entry);
        word.DedupeKey.ShouldBe($"entry:{entry.Id}");
        MaterialActivities.Read<ItemPayload>(word).ShouldBe(new ItemPayload(entry.Id));
    }

    [Fact]
    public void EssayChecked_IsKeyedByTheStoredCheckTime()
    {
        var note = new Note { Id = Guid.NewGuid(), UserId = _userId, MaterialId = _materialId, Title = "T", Type = NoteType.essay };

        var activity = MaterialActivities.EssayChecked(note, "2026-11-28T10:00:00Z", Now, 72, 250, 2, null);

        activity.DedupeKey.ShouldBe($"essay:{note.Id}:2026-11-28T10:00:00Z");
        MaterialActivities.Read<EssayPayload>(activity).ShouldBe(new EssayPayload(note.Id, 72, 250, 2, null));
    }

    [Theory]
    [InlineData(MaterialStatus.inprocess, MaterialStatus.finished, MaterialActivityType.MaterialCompleted)]
    [InlineData(MaterialStatus.tolearn, MaterialStatus.finished, MaterialActivityType.MaterialCompleted)]
    [InlineData(MaterialStatus.finished, MaterialStatus.inprocess, MaterialActivityType.MaterialReopened)]
    public void StatusChanged_ToOrFromFinished_IsHistory(MaterialStatus from, MaterialStatus to, MaterialActivityType type)
    {
        var material = Material(to, version: 4);

        var activity = MaterialActivities.StatusChanged(material, from, Now);

        activity.ShouldNotBeNull();
        activity.Type.ShouldBe(type);
        activity.DedupeKey.ShouldBe($"status:{material.Id}:4");
        MaterialActivities.Read<StatusPayload>(activity).ShouldBe(new StatusPayload(from, to));
    }

    [Theory]
    [InlineData(MaterialStatus.tolearn, MaterialStatus.inprocess)]
    [InlineData(MaterialStatus.finished, MaterialStatus.finished)]
    [InlineData(MaterialStatus.inprocess, MaterialStatus.inprocess)]
    public void StatusChanged_OtherChanges_AreNot(MaterialStatus from, MaterialStatus to)
    {
        MaterialActivities.StatusChanged(Material(to, version: 2), from, Now).ShouldBeNull();
    }

    [Fact]
    public void StatusPayload_RebuiltCompletion_HasNoFrom()
    {
        // The backfill writes {"from": null, "to": 2}
        var activity = new MaterialActivityEvent
        {
            DedupeKey = "status-backfill:x",
            OccurredAt = Now,
            CreatedAt = Now,
            Payload = System.Text.Json.JsonDocument.Parse("""{"from": null, "to": 2}"""),
        };

        MaterialActivities.Read<StatusPayload>(activity).ShouldBe(new StatusPayload(null, MaterialStatus.finished));
    }

    private Material Material(MaterialStatus status, int version) => new()
    {
        Id = _materialId,
        UserId = _userId,
        Title = "Norsk",
        Type = MaterialType.course,
        Status = status,
        IsActive = true,
        CreatedAt = Now,
        Version = version,
    };
}

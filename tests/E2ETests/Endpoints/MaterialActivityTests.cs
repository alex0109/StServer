using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Dictionary;
using Application.DTOs.Flashcard;
using Application.DTOs.Material;
using Application.DTOs.Note;
using Application.Interfaces;
using Application.Jobs;
using Application.MaterialHistory;
using Domain.Entities;
using Domain.Utility.Activity;
using Domain.Utility.Attempt;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Domain.Utility.Question;
using Domain.Utility.Result;
using Domain.Utility.Review;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// The activity log: written with the action, never without it, and rebuilt from older rows only once.
// Every test has its own user, so they can run in parallel on the shared database
public class MaterialActivityTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public MaterialActivityTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<List<MaterialActivityEvent>> EventsAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.MaterialActivityEvents.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.OccurredAt)
            .ToListAsync(Ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    [Fact]
    public async Task Actions_AreRecordedOnce_AndAnUndoneReviewLeavesNothing()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);

        var material = await ReadAsync<MaterialResponseDto>(await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Norsk A2", Type = MaterialType.course, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct));
        var dictionary = await ReadAsync<DictionaryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/materials/{material.Id}", new DictionaryCreateDto { Title = "Ord" }, JsonOptions, Ct));
        var entry = await ReadAsync<DictionaryEntryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/entries", new DictionaryEntryCreateDto { Term = "hund", Translation = "собака" }, JsonOptions, Ct));
        await ReadAsync<NoteResponseDto>(await client.PostAsJsonAsync(
            $"/api/materials/{material.Id}/notes", new NoteCreateDto { Title = "Notat", Type = NoteType.text }, JsonOptions, Ct));

        var session = await ReadAsync<FlashcardSessionResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/flashcards/sessions", new FlashcardSessionCreateDto { Mode = FlashcardSessionMode.All }, JsonOptions, Ct));
        var reviewId = Guid.NewGuid();
        var review = new FlashcardReviewCreateDto { Id = reviewId, EntryId = entry.Id, Rating = ReviewRating.Good };
        await ReadAsync<FlashcardReviewResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/flashcards/sessions/{session.Id}/reviews", review, JsonOptions, Ct));
        // A retried request is the same review
        await ReadAsync<FlashcardReviewResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/flashcards/sessions/{session.Id}/reviews", review, JsonOptions, Ct));

        (await client.PatchAsJsonAsync($"/api/materials/{material.Id}", new MaterialUpdateDto { Status = MaterialStatus.finished }, JsonOptions, Ct))
            .IsSuccessStatusCode.ShouldBeTrue();

        var events = await EventsAsync(userId);
        events.Select(x => x.Type).ShouldBe(
        [
            MaterialActivityType.WordAdded,
            MaterialActivityType.NoteCreated,
            MaterialActivityType.FlashcardReviewed,
            MaterialActivityType.MaterialCompleted,
        ]);
        events.ShouldAllBe(x => x.MaterialId == material.Id && !x.IsBackfilled);
        var reviewed = events.Single(x => x.Type == MaterialActivityType.FlashcardReviewed);
        reviewed.DedupeKey.ShouldBe(MaterialActivities.FlashcardKey(reviewId));
        MaterialActivities.Read<ReviewPayload>(reviewed)!.ContainerStartedAt.ShouldNotBeNull();

        // Undone while the session is still open: the review and its event go together
        var undo = await client.DeleteAsync($"/api/dictionaries/flashcards/sessions/{session.Id}/reviews/{reviewId}", Ct);
        undo.IsSuccessStatusCode.ShouldBeTrue();

        (await EventsAsync(userId)).ShouldNotContain(x => x.Type == MaterialActivityType.FlashcardReviewed);
    }

    [Fact]
    public async Task FailedSave_WritesNoEvent()
    {
        var userId = Guid.NewGuid();
        var material = await SeedMaterialAsync(userId);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var recorder = scope.ServiceProvider.GetRequiredService<IMaterialActivityRecorder>();
            var note = new Note
            {
                Id = Guid.NewGuid(), UserId = userId, MaterialId = material.Id, Title = "Notat", Type = NoteType.text,
                CreatedAt = DateTime.UtcNow,
            };
            recorder.Record(MaterialActivities.NoteCreated(note));
            // The action itself fails: its note points at a material that doesn't exist
            note.MaterialId = Guid.NewGuid();
            db.Notes.Add(note);

            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        }

        (await EventsAsync(userId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Backfill_RebuildsOlderRows_AndASecondRunAddsNothing()
    {
        var userId = Guid.NewGuid();
        var seeded = await SeedHistoryAsync(userId);

        var first = await RunBackfillAsync();
        var afterFirst = await EventsAsync(userId);
        var second = await RunBackfillAsync();
        var afterSecond = await EventsAsync(userId);

        first.ShouldBeGreaterThanOrEqualTo(afterFirst.Count);
        second.ShouldBe(0);
        afterSecond.Select(x => x.Id).ShouldBe(afterFirst.Select(x => x.Id));
        afterFirst.ShouldAllBe(x => x.IsBackfilled);

        var own = afterFirst.Where(x => x.MaterialId == seeded.Own.Id).ToList();
        own.Count(x => x.Type == MaterialActivityType.QuestionAnswered).ShouldBe(1);
        own.Count(x => x.Type == MaterialActivityType.QuestionReviewed).ShouldBe(1);
        own.Count(x => x.Type == MaterialActivityType.FlashcardReviewed).ShouldBe(2);
        own.Count(x => x.Type == MaterialActivityType.WordAdded).ShouldBe(1);
        own.Count(x => x.Type == MaterialActivityType.NoteCreated).ShouldBe(1);
        own.Count(x => x.Type == MaterialActivityType.EssayChecked).ShouldBe(1);
        own.Count(x => x.Type == MaterialActivityType.MaterialCompleted).ShouldBe(1);

        // The answer left when time ran out is not one; the progress reset is not a review
        own.Single(x => x.Type == MaterialActivityType.QuestionAnswered).DedupeKey
            .ShouldBe(MaterialActivities.AnswerKey(seeded.AnsweredResultId));

        // The state after the first review is what the second one started from
        var reviews = own.Where(x => x.Type == MaterialActivityType.FlashcardReviewed)
            .Select(x => MaterialActivities.Read<ReviewPayload>(x)!)
            .ToList();
        reviews[0].StateAfter.ShouldBe(FlashcardState.Learning);
        reviews[0].StabilityAfter.ShouldBe(0.5);
        reviews[0].Correct.ShouldBeFalse();
        reviews[1].StateAfter.ShouldBe(FlashcardState.Review);
        reviews[1].Correct.ShouldBeTrue();

        var essay = MaterialActivities.Read<EssayPayload>(own.Single(x => x.Type == MaterialActivityType.EssayChecked))!;
        essay.ShouldBe(new EssayPayload(seeded.EssayId, 64, 120, 2, null));
        MaterialActivities.Read<StatusPayload>(own.Single(x => x.Type == MaterialActivityType.MaterialCompleted))
            .ShouldBe(new StatusPayload(null, MaterialStatus.finished));

        // Words and notes that came with a copy are not the user's work, the review of one is
        var copy = afterFirst.Where(x => x.MaterialId == seeded.Copy.Id).ToList();
        copy.Select(x => x.Type).ShouldBe([MaterialActivityType.FlashcardReviewed]);
    }

    [Fact]
    public async Task Backfill_AfterLiveEvents_DoesNotRepeatThem()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var material = await ReadAsync<MaterialResponseDto>(await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Norsk B1", Type = MaterialType.course, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct));
        var dictionary = await ReadAsync<DictionaryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/materials/{material.Id}", new DictionaryCreateDto { Title = "Ord" }, JsonOptions, Ct));
        await ReadAsync<DictionaryEntryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/entries", new DictionaryEntryCreateDto { Term = "katt", Translation = "кіт" }, JsonOptions, Ct));
        (await client.PatchAsJsonAsync($"/api/materials/{material.Id}", new MaterialUpdateDto { Status = MaterialStatus.finished }, JsonOptions, Ct))
            .IsSuccessStatusCode.ShouldBeTrue();
        // Edited after finishing: the version moves, the completion must still not be rebuilt
        (await client.PatchAsJsonAsync($"/api/materials/{material.Id}", new MaterialUpdateDto { Title = "Norsk B1+" }, JsonOptions, Ct))
            .IsSuccessStatusCode.ShouldBeTrue();
        var live = await EventsAsync(userId);

        await RunBackfillAsync();

        var after = await EventsAsync(userId);
        after.Select(x => x.Id).ShouldBe(live.Select(x => x.Id));
        after.Count(x => x.Type == MaterialActivityType.MaterialCompleted).ShouldBe(1);
    }

    [Fact]
    public async Task DeletingTheMaterial_TakesItsHistory_DeletingAWordDoesNot()
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var material = await ReadAsync<MaterialResponseDto>(await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Norsk", Type = MaterialType.course, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct));
        var dictionary = await ReadAsync<DictionaryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/materials/{material.Id}", new DictionaryCreateDto { Title = "Ord" }, JsonOptions, Ct));
        var entry = await ReadAsync<DictionaryEntryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/{dictionary.Id}/entries", new DictionaryEntryCreateDto { Term = "fisk", Translation = "риба" }, JsonOptions, Ct));

        (await client.DeleteAsync($"/api/dictionaries/entries/{entry.Id}", Ct)).IsSuccessStatusCode.ShouldBeTrue();
        (await EventsAsync(userId)).ShouldHaveSingleItem().Type.ShouldBe(MaterialActivityType.WordAdded);

        (await client.DeleteAsync($"/api/materials/{material.Id}", Ct)).IsSuccessStatusCode.ShouldBeTrue();
        (await EventsAsync(userId)).ShouldBeEmpty();
    }

    private async Task<int> RunBackfillAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var job = ActivatorUtilities.CreateInstance<MaterialActivityBackfillJob>(scope.ServiceProvider);
        return await job.Run();
    }

    private async Task<Material> SeedMaterialAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var material = NewMaterial(userId, "Seed", MaterialStatus.inprocess, DateTime.UtcNow);
        db.Materials.Add(material);
        await db.SaveChangesAsync(Ct);
        return material;
    }

    private static Material NewMaterial(Guid userId, string title, MaterialStatus status, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Title = title,
        Type = MaterialType.course,
        Status = status,
        IsActive = true,
        CreatedAt = at,
        UpdatedAt = at,
    };

    private sealed record SeededHistory(Material Own, Material Copy, Guid AnsweredResultId, Guid EssayId);

    // A month of study from before the log existed, written straight into the tables
    private async Task<SeededHistory> SeedHistoryAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var start = DateTime.UtcNow.AddDays(-30);

        var own = NewMaterial(userId, "Own", MaterialStatus.finished, start);
        own.UpdatedAt = start.AddDays(20);
        var copy = NewMaterial(userId, "Library copy", MaterialStatus.inprocess, start);
        copy.ImportedFromLibraryItemId = Guid.NewGuid();
        copy.ImportedAt = start;

        // Attempt: one real answer, one row added when the time ran out
        var question = new Question
        {
            Id = Guid.NewGuid(), UserId = userId, Material = own, Title = "Hva heter du?", Answer = "Jeg heter",
            QuestionType = QuestionType.Open, QuestionDifficulty = QuestionDifficulty.Medium, CreatedAt = start,
        };
        var unanswered = new Question
        {
            Id = Guid.NewGuid(), UserId = userId, Material = own, Title = "Hvor bor du?", Answer = "I Oslo",
            QuestionType = QuestionType.Open, QuestionDifficulty = QuestionDifficulty.Easy, CreatedAt = start,
        };
        var assessment = new Assessment { Id = Guid.NewGuid(), UserId = userId, Material = own };
        var attempt = new Attempt
        {
            Id = Guid.NewGuid(), UserId = userId, Assessment = assessment, AttemptStatus = AttemptStatus.Finished,
            StartedAt = start.AddDays(1), FinishedAt = start.AddDays(1).AddMinutes(10),
        };
        var answered = new Result
        {
            Id = Guid.NewGuid(), UserId = userId, Attempt = attempt, Question = question, UserAnswer = "Jeg heter Ola",
            IsCorrect = true, Score = 90, Weight = 2, Rating = ReviewRating.Good, Method = EvaluationMethod.Fuzzy,
            AnsweredAt = start.AddDays(1).AddMinutes(2),
        };
        var timedOut = new Result
        {
            Id = Guid.NewGuid(), UserId = userId, Attempt = attempt, Question = unanswered, IsCorrect = false, Score = 0,
            Weight = 1, Rating = ReviewRating.Again, Method = EvaluationMethod.None, AnsweredAt = start.AddDays(1).AddMinutes(10),
        };

        // "Today": one question answered in a session; the attempt's own review log is not counted again
        var todaySession = new QuestionReviewSession { Id = Guid.NewGuid(), UserId = userId, StartedAt = start.AddDays(3) };
        var todayReview = new QuestionReview
        {
            Id = Guid.NewGuid(), UserId = userId, Question = question, Session = todaySession, Rating = ReviewRating.Easy,
            ReviewedAt = start.AddDays(3).AddMinutes(1),
        };
        var attemptReview = new QuestionReview
        {
            Id = Guid.NewGuid(), UserId = userId, Question = question, AttemptId = attempt.Id, ResultId = answered.Id,
            Rating = ReviewRating.Good, ReviewedAt = answered.AnsweredAt,
        };

        // Words: one added by hand, one copied with the library material and reviewed later
        var ownDictionary = new Dictionary { Id = Guid.NewGuid(), UserId = userId, Material = own, Title = "Ord", CreatedAt = start };
        var copyDictionary = new Dictionary { Id = Guid.NewGuid(), UserId = userId, Material = copy, Title = "Ord", CreatedAt = start };
        var word = new DictionaryEntry
        {
            Id = Guid.NewGuid(), Dictionary = ownDictionary, Term = "hund", Translation = "dog", CreatedAt = start.AddDays(2),
            Progress = new DictionaryEntryProgress
            {
                UserId = userId, State = FlashcardState.Review, Stability = 4, Due = start.AddDays(10), CreatedAt = start.AddDays(2),
            },
        };
        var copiedWord = new DictionaryEntry
        {
            Id = Guid.NewGuid(), Dictionary = copyDictionary, Term = "katt", Translation = "cat", CreatedAt = start,
        };
        var session = new FlashcardSession { Id = Guid.NewGuid(), UserId = userId, Dictionary = ownDictionary, StartedAt = start.AddDays(2) };
        var firstReview = new FlashcardReview
        {
            Id = Guid.NewGuid(), UserId = userId, Session = session, Entry = word, Rating = ReviewRating.Again,
            ReviewedAt = start.AddDays(2).AddMinutes(1), PrevState = FlashcardState.New,
        };
        var secondReview = new FlashcardReview
        {
            Id = Guid.NewGuid(), UserId = userId, Session = session, Entry = word, Rating = ReviewRating.Good,
            ReviewedAt = start.AddDays(2).AddMinutes(2), PrevState = FlashcardState.Learning, PrevStability = 0.5,
        };
        var copiedReview = new FlashcardReview
        {
            Id = Guid.NewGuid(), UserId = userId, Entry = copiedWord, Rating = ReviewRating.Good,
            ReviewedAt = start.AddDays(4), PrevState = FlashcardState.New,
        };
        var reset = new FlashcardReview
        {
            Id = Guid.NewGuid(), UserId = userId, Entry = copiedWord, Rating = ReviewRating.Manual,
            ReviewedAt = start.AddDays(5), PrevState = FlashcardState.Review,
        };

        // Notes: an essay with its last check, and a note copied with the library material
        var essay = new Note
        {
            Id = Guid.NewGuid(), UserId = userId, Material = own, Title = "Min familie", Type = NoteType.essay,
            CreatedAt = start.AddDays(6), UpdatedAt = start.AddDays(6),
            EssayReview = JsonDocument.Parse($$"""
                {"score": 64, "criteria": [], "strengths": [], "improvements": [],
                 "corrections": [{"original": "a"}, {"original": "b"}], "wordCount": 120, "language": "uk",
                 "isTextTruncated": false, "checkedAt": "{{start.AddDays(7):O}}", "format": null}
                """),
        };
        var copiedNote = new Note
        {
            Id = Guid.NewGuid(), UserId = userId, Material = copy, Title = "Copied", Type = NoteType.text,
            CreatedAt = start, UpdatedAt = start,
        };

        db.AddRange(own, copy, question, unanswered, assessment, attempt, answered, timedOut, todaySession, todayReview,
            attemptReview, ownDictionary, copyDictionary, word, copiedWord, session, firstReview, secondReview, copiedReview,
            reset, essay, copiedNote);
        await db.SaveChangesAsync(Ct);

        return new SeededHistory(own, copy, answered.Id, essay.Id);
    }
}

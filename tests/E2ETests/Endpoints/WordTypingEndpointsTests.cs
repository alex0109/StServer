using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.Dictionary;
using Application.DTOs.Flashcard;
using Application.DTOs.Material;
using Application.Evaluators;
using Application.MaterialHistory;
using Domain.Utility.Activity;
using Domain.Utility.Dictionary;
using Domain.Utility.Flashcard;
using Domain.Utility.Material;
using Domain.Utility.Review;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// "Type the word": the server checks the answer and records the review; "I was right" takes a wrong one back.
// Every test has its own user, so they can run in parallel on the shared database
public class WordTypingEndpointsTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public WordTypingEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Ct))!;
    }

    private sealed record Seed(HttpClient Client, Guid UserId, Guid DictionaryId, Dictionary<string, DictionaryEntryResponseDto> Entries);

    // A German dictionary: "der Hund", "das Fahrrad", "die Katze"
    private async Task<Seed> SeedAsync(string? language = "de")
    {
        var userId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);

        var material = await ReadAsync<MaterialResponseDto>(await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Deutsch A2", Type = MaterialType.course, Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct));
        var dictionary = await ReadAsync<DictionaryResponseDto>(await client.PostAsJsonAsync(
            $"/api/dictionaries/materials/{material.Id}", new DictionaryCreateDto { Title = "Wörter" }, JsonOptions, Ct));
        if (language is not null)
            await ReadAsync<DictionaryResponseDto>(await client.PutAsJsonAsync(
                $"/api/dictionaries/{dictionary.Id}/language", new DictionaryLanguageDto { Language = language }, JsonOptions, Ct));

        var entries = new Dictionary<string, DictionaryEntryResponseDto>();
        foreach (var (term, article, translation) in new[] { ("Hund", "der", "собака"), ("Fahrrad", "das", "велосипед"), ("Katze", "die", "кіт") })
        {
            entries[term] = await ReadAsync<DictionaryEntryResponseDto>(await client.PostAsJsonAsync(
                $"/api/dictionaries/{dictionary.Id}/entries", new DictionaryEntryCreateDto
                {
                    Term = term, Article = article, PartOfSpeech = PartOfSpeech.Noun, Translation = translation,
                }, JsonOptions, Ct));
        }

        return new Seed(client, userId, dictionary.Id, entries);
    }

    private static async Task<FlashcardSessionResponseDto> StartAsync(Seed seed, SessionExercise exercise) =>
        await ReadAsync<FlashcardSessionResponseDto>(await seed.Client.PostAsJsonAsync(
            $"/api/dictionaries/{seed.DictionaryId}/flashcards/sessions",
            new FlashcardSessionCreateDto { Mode = FlashcardSessionMode.All, Exercise = exercise }, JsonOptions, Ct));

    private static Task<HttpResponseMessage> TypeAsync(HttpClient client, Guid sessionId, FlashcardTypingDto dto) =>
        client.PostAsJsonAsync($"/api/dictionaries/flashcards/sessions/{sessionId}/typing", dto, JsonOptions, Ct);

    private static FlashcardTypingDto Typed(Guid entryId, string answer, Guid? reviewId = null) =>
        new() { ReviewId = reviewId ?? Guid.NewGuid(), EntryId = entryId, Answer = answer, DurationMs = 3000 };

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    [Fact]
    public async Task TypedAnswers_AreChecked_AndRecordedAsTypingReviews()
    {
        var seed = await SeedAsync();
        var session = await StartAsync(seed, SessionExercise.Typing);

        session.Exercise.ShouldBe(SessionExercise.Typing);
        session.Exercises.Values.ShouldAllBe(x => x == FlashcardExercise.Typing);

        var right = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(seed.Client, session.Id, Typed(seed.Entries["Hund"].Id, "der Hund")));
        right.Verdict.ShouldBe(ExerciseVerdict.Correct);
        right.Review.Rating.ShouldBe(ReviewRating.Good);
        right.Review.Exercise.ShouldBe(FlashcardExercise.Typing);

        // One letter off: almost, the word was nearly known
        var almost = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(seed.Client, session.Id, Typed(seed.Entries["Fahrrad"].Id, "das Farrad")));
        almost.Verdict.ShouldBe(ExerciseVerdict.Almost);
        almost.Reason.ShouldBe(TypingReason.Typo);
        almost.Expected.ShouldBe("das Fahrrad");
        almost.Highlight.ShouldNotBeEmpty();
        almost.Review.Rating.ShouldBe(ReviewRating.Hard);

        var wrong = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(seed.Client, session.Id, Typed(seed.Entries["Katze"].Id, "die Maus")));
        wrong.Verdict.ShouldBe(ExerciseVerdict.Wrong);
        wrong.Expected.ShouldBe("die Katze");
        wrong.Review.Rating.ShouldBe(ReviewRating.Again);

        var reviews = await WithDbAsync(db => db.FlashcardReviews.AsNoTracking().Where(x => x.SessionId == session.Id).ToListAsync(Ct));
        reviews.Count.ShouldBe(3);
        reviews.ShouldAllBe(x => x.Exercise == FlashcardExercise.Typing && !x.Overridden);
        reviews.Single(x => x.EntryId == seed.Entries["Fahrrad"].Id).Verdict.ShouldBe(ExerciseVerdict.Almost);
    }

    [Fact]
    public async Task TheDictionaryLanguage_BringsItsRules()
    {
        var german = await SeedAsync();
        var germanSession = await StartAsync(german, SessionExercise.Typing);
        // German nouns are capitalised: a lowercase noun is right, with a hint
        var lower = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(
            german.Client, germanSession.Id, Typed(german.Entries["Hund"].Id, "der hund")));
        lower.Verdict.ShouldBe(ExerciseVerdict.Correct);
        lower.Hint.ShouldBe("nouns_capitalized");

        // A wrong article is almost
        var article = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(
            german.Client, germanSession.Id, Typed(german.Entries["Katze"].Id, "der Katze")));
        article.Verdict.ShouldBe(ExerciseVerdict.Almost);
        article.Reason.ShouldBe(TypingReason.WrongArticle);

        // No language: the general check, no hint about nouns
        var unknown = await SeedAsync(language: null);
        var unknownSession = await StartAsync(unknown, SessionExercise.Typing);
        var plain = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(
            unknown.Client, unknownSession.Id, Typed(unknown.Entries["Hund"].Id, "der hund")));
        plain.Verdict.ShouldBe(ExerciseVerdict.Correct);
        plain.Hint.ShouldBeNull();
    }

    [Fact]
    public async Task ARetriedCheck_KeepsTheFirstVerdict_AndRecordsOneReview()
    {
        var seed = await SeedAsync();
        var session = await StartAsync(seed, SessionExercise.Typing);
        var dto = Typed(seed.Entries["Katze"].Id, "die Maus");

        var first = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(seed.Client, session.Id, dto));
        // The same review id with another answer can't change what was recorded
        var retry = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(seed.Client, session.Id, Typed(dto.EntryId, "die Katze", dto.ReviewId)));

        retry.Verdict.ShouldBe(first.Verdict);
        retry.Review.Id.ShouldBe(first.Review.Id);
        (await WithDbAsync(db => db.FlashcardReviews.CountAsync(x => x.SessionId == session.Id, Ct))).ShouldBe(1);

        // Another word under the same id is a conflict
        (await TypeAsync(seed.Client, session.Id, Typed(seed.Entries["Hund"].Id, "der Hund", dto.ReviewId))).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task SomeoneElsesSession_IsNotFound()
    {
        var seed = await SeedAsync();
        var session = await StartAsync(seed, SessionExercise.Typing);
        var stranger = _factory.CreateAuthenticatedClient(Guid.NewGuid());

        (await TypeAsync(stranger, session.Id, Typed(seed.Entries["Hund"].Id, "der Hund"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task IWasRight_TakesBackAWrongAnswer_OnceAndOnlyForTheLearner()
    {
        var seed = await SeedAsync();
        var session = await StartAsync(seed, SessionExercise.Typing);

        var wrong = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(
            seed.Client, session.Id, Typed(seed.Entries["Katze"].Id, "die Mieze")));
        wrong.Verdict.ShouldBe(ExerciseVerdict.Wrong);

        var url = $"/api/dictionaries/flashcards/sessions/{session.Id}/reviews/{wrong.Review.Id}/override";
        var taken = await ReadAsync<FlashcardReviewResponseDto>(await seed.Client.PostAsync(url, null, Ct));
        taken.Rating.ShouldBe(ReviewRating.Good);
        taken.Overridden.ShouldBeTrue();
        taken.Verdict.ShouldBe(ExerciseVerdict.Wrong);

        // A retry is the same correction
        var again = await ReadAsync<FlashcardReviewResponseDto>(await seed.Client.PostAsync(url, null, Ct));
        again.Id.ShouldBe(taken.Id);

        // The wrong answer is gone, one corrected review stays
        var reviews = await WithDbAsync(db => db.FlashcardReviews.AsNoTracking().Where(x => x.SessionId == session.Id).ToListAsync(Ct));
        reviews.Single().Id.ShouldBe(taken.Id);
        reviews.Single().Overridden.ShouldBeTrue();

        // Its history says so, so groups give it no point
        var events = await WithDbAsync(db => db.MaterialActivityEvents.AsNoTracking()
            .Where(x => x.UserId == seed.UserId && x.Type == MaterialActivityType.FlashcardReviewed).ToListAsync(Ct));
        var payload = MaterialActivities.Read<ReviewPayload>(events.Single())!;
        payload.Overridden.ShouldBeTrue();
        payload.Exercise.ShouldBe(FlashcardExercise.Typing);
        MaterialActivities.ToPoint(events.Single()).Overridden.ShouldBeTrue();

        // Only a wrong typed answer can be taken back
        var right = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(seed.Client, session.Id, Typed(seed.Entries["Hund"].Id, "der Hund")));
        (await seed.Client.PostAsync($"/api/dictionaries/flashcards/sessions/{session.Id}/reviews/{right.Review.Id}/override", null, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var stranger = _factory.CreateAuthenticatedClient(Guid.NewGuid());
        (await stranger.PostAsync(url, null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Mixed_TypesTheWordsTheLearnerKnows()
    {
        var seed = await SeedAsync();

        // "Easy" on a new card makes it a known one
        var cards = await StartAsync(seed, SessionExercise.Cards);
        cards.Exercises.Values.ShouldAllBe(x => x == FlashcardExercise.Card);
        await ReadAsync<FlashcardReviewResponseDto>(await seed.Client.PostAsJsonAsync(
            $"/api/dictionaries/flashcards/sessions/{cards.Id}/reviews",
            new FlashcardReviewCreateDto { Id = Guid.NewGuid(), EntryId = seed.Entries["Hund"].Id, Rating = ReviewRating.Easy }, JsonOptions, Ct));
        await seed.Client.PostAsync($"/api/dictionaries/flashcards/sessions/{cards.Id}/finish", null, Ct);

        var mixed = await StartAsync(seed, SessionExercise.Mixed);

        mixed.Exercise.ShouldBe(SessionExercise.Mixed);
        mixed.Exercises[seed.Entries["Hund"].Id].ShouldBe(FlashcardExercise.Typing);
        mixed.Exercises[seed.Entries["Katze"].Id].ShouldBe(FlashcardExercise.Card);
        mixed.Exercises[seed.Entries["Fahrrad"].Id].ShouldBe(FlashcardExercise.Card);
    }

    [Fact]
    public async Task TheLearnersOwnAlternatives_CountAsRight()
    {
        var seed = await SeedAsync();
        var entry = seed.Entries["Fahrrad"];

        var updated = await ReadAsync<DictionaryEntryResponseDto>(await seed.Client.PutAsJsonAsync(
            $"/api/dictionaries/entries/{entry.Id}", new DictionaryEntryUpdateDto { Alternatives = ["das Rad", " das Rad ", ""] }, JsonOptions, Ct));
        updated.Alternatives.ShouldBe(["das Rad"]);

        var session = await StartAsync(seed, SessionExercise.Typing);
        var result = await ReadAsync<FlashcardTypingResponseDto>(await TypeAsync(seed.Client, session.Id, Typed(entry.Id, "das Rad")));
        result.Verdict.ShouldBe(ExerciseVerdict.Correct);
        result.Reason.ShouldBe(TypingReason.Equivalent);

        var tooMany = new DictionaryEntryUpdateDto { Alternatives = Enumerable.Range(0, 11).Select(i => $"w{i}").ToList() };
        (await seed.Client.PutAsJsonAsync($"/api/dictionaries/entries/{entry.Id}", tooMany, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}

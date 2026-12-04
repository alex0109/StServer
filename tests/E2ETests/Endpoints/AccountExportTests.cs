using System.IO.Compression;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Account;
using Application.DTOs.Onboarding;
using Domain.Entities;
using Domain.Utility.Dictionary;
using Domain.Utility.Flashcard;
using Domain.Utility.Group;
using Domain.Utility.Material;
using Domain.Utility.Onboarding;
using Domain.Utility.WordExercise;
using Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace E2ETests.Endpoints;

// The export holds what the newer features keep about the user, and nothing about other people
public class AccountExportTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public AccountExportTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task TheExport_HasGroups_Nudges_Onboarding_AndWordChecks()
    {
        var userId = Guid.NewGuid();
        var friendId = Guid.NewGuid();
        var client = _factory.CreateAuthenticatedClient(userId);
        var now = DateTime.UtcNow;

        (await client.PutAsJsonAsync("/api/onboarding", new OnboardingAnswersDto
        {
            Step = 1, Subject = OnboardingSubject.Language, TargetLanguage = "nb", Goal = OnboardingGoal.Work,
        }, Ct)).IsSuccessStatusCode.ShouldBeTrue();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var material = new Material
            {
                Id = Guid.NewGuid(), UserId = userId, Title = "Norsk", Type = MaterialType.course, Status = MaterialStatus.inprocess,
                IsActive = true, CreatedAt = now,
            };
            var dictionary = new Dictionary { Id = Guid.NewGuid(), UserId = userId, Material = material, Title = "Ord", Language = "nb", CreatedAt = now };
            var entry = new DictionaryEntry
            {
                Id = Guid.NewGuid(), Dictionary = dictionary, Term = "hund", Translation = "собака", Alternatives = ["bikkje"],
                PartOfSpeech = PartOfSpeech.Noun, CreatedAt = now,
            };
            var group = new StudyGroup
            {
                Id = Guid.NewGuid(), OwnerUserId = userId, Name = "Norsk sammen", SourceType = SyncSourceType.Material,
                SourceId = material.Id, TimeZone = "Europe/Oslo", InviteToken = Guid.NewGuid().ToString("N"), MaxMembers = 20, CreatedAt = now,
            };
            group.Members.Add(new GroupMember { Id = Guid.NewGuid(), UserId = userId, MaterialId = material.Id, JoinedAt = now });
            group.Members.Add(new GroupMember { Id = Guid.NewGuid(), UserId = friendId, JoinedAt = now });
            var session = new FlashcardSession
            {
                Id = Guid.NewGuid(), UserId = userId, DictionaryId = dictionary.Id, Mode = FlashcardSessionMode.All, CardsTotal = 1, StartedAt = now,
            };
            db.AddRange(material, dictionary, entry, group, session);
            db.GroupNudges.Add(new GroupNudge
            {
                Id = Guid.NewGuid(), Group = group, FromUserId = friendId, ToUserId = userId, Phrase = default,
                LocalDate = DateOnly.FromDateTime(now), CreatedAt = now,
            });
            db.WordExerciseAttempts.Add(new WordExerciseAttempt
            {
                Id = Guid.NewGuid(), UserId = userId, EntryId = entry.Id, SessionId = session.Id, Exercise = FlashcardExercise.Sentence,
                Language = AnswerLanguage.Target, Answer = "Hunden min er stor.", Status = WordCheckStatus.Done,
                Verdict = WordCheckVerdict.Correct, CreatedAt = now,
            });
            await db.SaveChangesAsync(Ct);
        }

        var response = await client.GetAsync("/api/account/export", Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        await using var stream = await response.Content.ReadAsStreamAsync(Ct);
        using var zip = new ZipArchive(stream);
        await using var data = zip.GetEntry(AccountExportArchive.DataFileName)!.Open();
        var export = await JsonDocument.ParseAsync(data, cancellationToken: Ct);
        var root = export.RootElement;

        var membership = root.GetProperty("groups").EnumerateArray().Single();
        membership.GetProperty("groupName").GetString().ShouldBe("Norsk sammen");
        membership.GetProperty("isOwner").GetBoolean().ShouldBeTrue();

        // Got from a friend: the phrase and the day, never who
        var nudge = root.GetProperty("nudges").EnumerateArray().Single();
        nudge.GetProperty("sent").GetBoolean().ShouldBeFalse();
        nudge.GetRawText().ShouldNotContain(friendId.ToString());

        root.GetProperty("onboarding").GetProperty("targetLanguage").GetString().ShouldBe("nb");
        root.GetProperty("wordChecks").EnumerateArray().Single().GetProperty("answer").GetString().ShouldBe("Hunden min er stor.");

        var word = root.GetProperty("dictionaries").EnumerateArray().Single().GetProperty("words").EnumerateArray().Single();
        word.GetProperty("alternatives").EnumerateArray().Single().GetString().ShouldBe("bikkje");

        // Nothing of the other member anywhere in the file
        root.GetRawText().ShouldNotContain(friendId.ToString());
    }
}

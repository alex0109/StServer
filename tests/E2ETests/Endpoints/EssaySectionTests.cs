using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Ai;
using Application.DTOs.Essay;
using Application.DTOs.Material;
using Application.DTOs.Note;
using Application.DTOs.RichTextDocument;
using Application.Essays;
using Application.Interfaces;
using Application.Jobs;
using Domain.Utility.Essay;
using Domain.Utility.Material;
using Domain.Utility.Note;
using Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;
using LegacyReview = Application.Essays.EssayReview;

namespace E2ETests.Endpoints;

// The essays section: writing, autosave, ownership, library topics, the move of essay notes
public class EssaySectionTests : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ApiFactory _factory;
    // The section on (the shared host keeps it off, as production does until it is switched on)
    private readonly WebApplicationFactory<Program> _on;

    public EssaySectionTests(ApiFactory factory)
    {
        _factory = factory;
        _on = factory.WithWebHostBuilder(_ => { });
    }

    private HttpClient On(Guid? userId = null)
    {
        var client = _on.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, (userId ?? Guid.NewGuid()).ToString());
        return client;
    }

    private HttpClient OnAdmin()
    {
        var client = On(ApiFactory.AdminUserId);
        client.DefaultRequestHeaders.Add(TestAuthHandler.SecondFactorHeader, "1");
        return client;
    }

    private async Task SeedTopicsAsync()
    {
        using var scope = _on.Services.CreateScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<IEssayPromptSeeder>().SeedAsync();
        }
        catch (DbUpdateException)
        {
            // Another test seeded at the same moment
        }
    }

    private static async Task<EssayDto> CreateAsync(HttpClient client, EssayCreateDto dto)
    {
        var response = await client.PostAsJsonAsync("/api/essays", dto, JsonOptions, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct))!;
    }

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, EssayDto essay, string text, int version) =>
        client.PutAsJsonAsync($"/api/essays/{essay.Id}/drafts/{essay.Draft.Id}",
            new EssayDraftSaveDto { Text = text, Version = version }, JsonOptions, Ct);

    private static async Task<Guid> CreateMaterialAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/materials", new MaterialCreateDto
        {
            Title = "Norsk",
            Type = MaterialType.practice,
            Status = MaterialStatus.inprocess,
        }, JsonOptions, Ct);
        return (await response.Content.ReadFromJsonAsync<MaterialResponseDto>(JsonOptions, Ct))!.Id;
    }

    private static Node Paragraph(string text) => new() { Type = "paragraph", Content = [new Node { Type = "text", Text = text }] };

    // An essay note as it was stored before the essays section; the API no longer makes or edits them
    private async Task<Guid> InsertEssayNoteAsync(Guid userId, Guid materialId, string title, string[] paragraphs,
        string? task = null, string? format = null, LegacyReview? review = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var note = new Domain.Entities.Note
        {
            Id = Guid.NewGuid(), UserId = userId, MaterialId = materialId, Title = title, Type = NoteType.essay,
            TextContent = System.Text.Json.JsonSerializer.SerializeToDocument(new RichTextDocument { Type = "doc", Content = paragraphs.Select(Paragraph).ToList() }),
            EssayTask = task, EssayFormat = format, EssayReview = review is null ? null : EssayRules.ToDocument(review),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Notes.Add(note);
        await db.SaveChangesAsync(Ct);
        return note.Id;
    }

    private async Task WriteNoteAsync(Guid noteId, string text)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var note = await db.Notes.SingleAsync(x => x.Id == noteId, Ct);
        note.TextContent = System.Text.Json.JsonSerializer.SerializeToDocument(new RichTextDocument { Type = "doc", Content = [Paragraph(text)] });
        note.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Ct);
    }

    private async Task MoveAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EssayNoteMigrationJob>().Run();
    }

    [Fact]
    public async Task Section_IsOnForEveryone()
    {
        var client = _factory.CreateAuthenticatedClient();

        (await client.GetAsync("/api/essays", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetStringAsync("/api/features", Ct)).ShouldContain("\"essays\":true");
    }

    [Fact]
    public async Task EssayFromALibraryTopic_CopiesTheTask_AndIsListed()
    {
        await SeedTopicsAsync();
        var client = On();
        var topics = await client.GetFromJsonAsync<List<EssayPromptDto>>("/api/essay-prompts?language=de&level=B2", JsonOptions, Ct);
        var goethe = topics!.First(x => x.Format == "Goethe/B2/Essay");
        topics.ShouldAllBe(x => x.Language == "de" && x.Level == "B2");

        var essay = await CreateAsync(client, new EssayCreateDto { PromptId = goethe.Id });

        essay.Title.ShouldBe(goethe.Title);
        essay.Task.ShouldBe(goethe.Text);
        essay.Language.ShouldBe("de");
        essay.Format.ShouldBe("Goethe/B2/Essay");
        essay.MinWords.ShouldBe(150);
        essay.TimeLimitMinutes.ShouldBe(50);
        essay.Status.ShouldBe(EssayStatus.Draft);
        essay.Draft.Text.ShouldBe("");

        var list = await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays?language=de", JsonOptions, Ct);
        list!.Single().Id.ShouldBe(essay.Id);
        (await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays?language=nb", JsonOptions, Ct))!.ShouldBeEmpty();
    }

    [Fact]
    public async Task OwnEssay_ExamFormatDecidesTheLanguage_AndBadInputIsRefused()
    {
        var client = On();

        var exam = await CreateAsync(client, new EssayCreateDto { Title = "Brev", Language = "de", Format = "Norskprove/B1/Letter" });
        exam.Language.ShouldBe("nb");
        exam.Level.ShouldBe("B1");
        exam.MinWords.ShouldBe(80);

        var general = await CreateAsync(client, new EssayCreateDto { Language = "en-GB", Level = "B1", Task = "Describe your town.\nWhat do you like?" });
        general.Title.ShouldBe("Describe your town.");
        general.MinWords.ShouldBe(100);
        general.MaxWords.ShouldBe(150);

        (await client.PostAsJsonAsync("/api/essays", new EssayCreateDto { Title = "x", Language = "xx" }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/essays", new EssayCreateDto { Title = "x", Language = "de", Format = "Goethe/A1/Essay" }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/essays", new EssayCreateDto { Title = "x", Language = "de", MaterialId = Guid.NewGuid() }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Autosave_CountsWordsOnTheServer_AndRefusesAStaleVersion()
    {
        var client = On();
        var essay = await CreateAsync(client, new EssayCreateDto { Title = "Min dag", Language = "nb" });

        var first = await SaveAsync(client, essay, "Jeg står opp klokka sju.\r\nSå drikker jeg kaffe.", 1);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var saved = await first.Content.ReadFromJsonAsync<EssayDraftSavedDto>(JsonOptions, Ct);
        saved!.Version.ShouldBe(2);
        saved.WordCount.ShouldBe(9);

        // A second tab still at version 1 does not overwrite the text
        var stale = await SaveAsync(client, essay, "Tekst fra en gammel fane.", 1);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var conflict = await stale.Content.ReadFromJsonAsync<EssayDraftConflictDto>(JsonOptions, Ct);
        conflict!.Text.ShouldBe("Jeg står opp klokka sju.\nSå drikker jeg kaffe.");
        conflict.Version.ShouldBe(2);

        // "Keep mine": sent again with the server's version
        (await SaveAsync(client, essay, "Tekst fra en gammel fane.", conflict.Version)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var reloaded = await client.GetFromJsonAsync<EssayDto>($"/api/essays/{essay.Id}", JsonOptions, Ct);
        reloaded!.Draft.Text.ShouldBe("Tekst fra en gammel fane.");
        reloaded.Draft.Version.ShouldBe(3);

        (await SaveAsync(client, essay, new string('a', EssayRules.MaxEssayLength + 1), 3)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Nothing is submitted yet, so there is no new draft to start
        (await client.PostAsync($"/api/essays/{essay.Id}/drafts", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AnotherUsersEssay_IsNotFoundForEverything()
    {
        var owner = On();
        var essay = await CreateAsync(owner, new EssayCreateDto { Title = "Privat", Language = "de" });
        var other = On();

        (await other.GetAsync($"/api/essays/{essay.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await SaveAsync(other, essay, "Übernommen", 1)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.PatchAsJsonAsync($"/api/essays/{essay.Id}", new EssayUpdateDto { Title = "Meins" }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.PostAsync($"/api/essays/{essay.Id}/drafts", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.DeleteAsync($"/api/essays/{essay.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct))!.ShouldBeEmpty();

        (await owner.GetAsync($"/api/essays/{essay.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await owner.DeleteAsync($"/api/essays/{essay.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await owner.GetAsync($"/api/essays/{essay.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task EssaysOfAMaterial_GoWithIt()
    {
        var client = On();
        var materialId = await CreateMaterialAsync(client);
        var essay = await CreateAsync(client, new EssayCreateDto { Title = "I materialet", Language = "nb", MaterialId = materialId });
        essay.MaterialTitle.ShouldBe("Norsk");

        (await client.DeleteAsync($"/api/materials/{materialId}", Ct)).EnsureSuccessStatusCode();

        (await client.GetAsync($"/api/essays/{essay.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task EssayNotes_MoveWithEveryCharacter_OnceOnly_AndStayAsNotes()
    {
        // Written before the essays section, the way essays existed then
        var userId = Guid.NewGuid();
        var materialId = await CreateMaterialAsync(On(userId));
        const string first = "Jeg bor i Bergen. Det regner mye — men byen er «vakker»!";
        const string second = "Fjellene er fine 🌧️ og folk er hyggelige.";
        var noteId = await InsertEssayNoteAsync(userId, materialId, "Hjemby", [first, second], "Beskriv byen din.", "Norskprove/B1/Essay",
            new LegacyReview
            {
                Score = 70,
                Criteria = [new EssayCriterionScore(EssayCriterion.Grammar, 70, "Bra.")],
                Strengths = ["Tydelig"],
                Improvements = ["Flere eksempler"],
                Corrections = [new Application.Essays.EssayCorrection("regner mye", "regner mye", "Ok.", EssayCorrectionCategory.Style)],
                WordCount = 19,
                Language = "uk",
                IsTextTruncated = false,
                CheckedAt = DateTime.UtcNow,
                Format = "Norskprove/B1/Essay",
                ExamResult = "B1",
            });
        var note = new { Id = noteId };

        EssayMigrationReportDto report;
        await using (var scope = _factory.Services.CreateAsyncScope())
            report = await scope.ServiceProvider.GetRequiredService<EssayNoteMigrationJob>().Run();
        report.Migrated.ShouldBeGreaterThanOrEqualTo(1);

        var client = On(userId);
        var essays = await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct);
        var moved = await client.GetFromJsonAsync<EssayDto>($"/api/essays/{essays!.Single().Id}", JsonOptions, Ct);
        moved!.Draft.Text.ShouldBe(first + "\n" + second);
        moved.Title.ShouldBe("Hjemby");
        moved.Task.ShouldBe("Beskriv byen din.");
        moved.Language.ShouldBe("nb");
        moved.MaterialId.ShouldBe(materialId);
        moved.Status.ShouldBe(EssayStatus.Reviewed);
        moved.Draft.SubmittedAt.ShouldNotBeNull();
        moved.Review!.IsLegacy.ShouldBeTrue();
        moved.Review.Score.ShouldBe(70);
        moved.Review.ExamResult.ShouldBe("B1");
        var correction = moved.Review.Corrections.Single();
        moved.Draft.Text[correction.Start!.Value..correction.End!.Value].ShouldBe("regner mye");

        // A second run adds nothing, and the check finds this note in order
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var job = scope.ServiceProvider.GetRequiredService<EssayNoteMigrationJob>();
            await job.Run();
            var check = await job.Check();
            check.MissingNoteIds.ShouldNotContain(note.Id);
            check.MismatchedNoteIds.ShouldNotContain(note.Id);
        }
        (await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct))!.Count.ShouldBe(1);

        // The note is still there, points to its essay, and can't be edited
        var notes = await client.GetFromJsonAsync<List<NoteResponseDto>>($"/api/materials/{materialId}/notes", JsonOptions, Ct);
        notes!.Single().MovedToEssayId.ShouldBe(moved.Id);
        (await client.PatchAsJsonAsync($"/api/materials/{materialId}/notes/{note.Id}", new NoteUpdateDto { Title = "x" }, JsonOptions, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync($"/api/materials/{materialId}/notes",
            new NoteCreateDto { Title = "Ny", Type = NoteType.essay }, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // A new draft continues after the old check
        var next = await client.PostAsync($"/api/essays/{moved.Id}/drafts", null, Ct);
        next.StatusCode.ShouldBe(HttpStatusCode.OK);
        var withDraft = await next.Content.ReadFromJsonAsync<EssayDto>(JsonOptions, Ct);
        withDraft!.Draft.VersionNumber.ShouldBe(2);
        withDraft.Draft.Text.ShouldBe(moved.Draft.Text);
        withDraft.Status.ShouldBe(EssayStatus.Draft);
    }

    [Fact]
    public async Task NoteEditedAfterTheMove_IsCopiedAgain_WhileTheEssayIsUntouched()
    {
        var userId = Guid.NewGuid();
        var materialId = await CreateMaterialAsync(On(userId));
        var noteId = await InsertEssayNoteAsync(userId, materialId, "Utkast", ["Første versjon."]);
        Task Write(string text) => WriteNoteAsync(noteId, text);

        await MoveAsync();
        await Write("Andre versjon, skrevet etterpå.");
        await MoveAsync();

        var client = On(userId);
        var essayId = (await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct))!.Single().Id;
        (await client.GetFromJsonAsync<EssayDto>($"/api/essays/{essayId}", JsonOptions, Ct))!.Draft.Text.ShouldBe("Andre versjon, skrevet etterpå.");

        // Once written in the section, the essay is the user's copy and the note no longer changes it
        var essay = await client.GetFromJsonAsync<EssayDto>($"/api/essays/{essayId}", JsonOptions, Ct);
        (await SaveAsync(client, essay!, "Skrevet i essays.", essay!.Draft.Version)).EnsureSuccessStatusCode();
        await Write("Tredje versjon i notatet.");
        await MoveAsync();
        (await client.GetFromJsonAsync<EssayDto>($"/api/essays/{essayId}", JsonOptions, Ct))!.Draft.Text.ShouldBe("Skrevet i essays.");
    }

    [Fact]
    public async Task MovedNotes_AreDeletedOnlyWhenTheirEssayIsVerified_AndTheirQuestionsStay()
    {
        var userId = Guid.NewGuid();
        var client = On(userId);
        var materialId = await CreateMaterialAsync(client);
        var same = await InsertEssayNoteAsync(userId, materialId, "Lik", ["Samme tekst i notatet og essayet."]);
        var written = await InsertEssayNoteAsync(userId, materialId, "Skrevet videre", ["Starten."]);
        var unreadable = Guid.NewGuid();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Notes.Add(new Domain.Entities.Note
            {
                Id = unreadable, UserId = userId, MaterialId = materialId, Title = "Ødelagt", Type = NoteType.essay,
                TextContent = System.Text.Json.JsonDocument.Parse("""{"type":"doc","content":[{"type":"paragraph","content":"x","text":"ord her"}]}"""),
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }
        // A question made from a note it will lose
        var question = await (await client.PostAsJsonAsync($"/api/materials/{materialId}/questions/open", new Application.DTOs.Question.OpenQuestionCreateDto
        {
            MaterialId = materialId, NoteId = same, Title = "Hva står i teksten?", Answer = "Samme tekst",
            QuestionDifficulty = Domain.Utility.Question.QuestionDifficulty.Easy,
        }, JsonOptions, Ct)).Content.ReadFromJsonAsync<Application.DTOs.Question.QuestionResponseDto>(JsonOptions, Ct);

        await MoveAsync();
        var writtenEssay = (await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct))!.Single(x => x.Title == "Skrevet videre");
        var essay = await client.GetFromJsonAsync<EssayDto>($"/api/essays/{writtenEssay.Id}", JsonOptions, Ct);
        (await SaveAsync(client, essay!, "Starten, og mye mer skrevet i essays.", essay!.Draft.Version)).EnsureSuccessStatusCode();

        var user = On(Guid.NewGuid());
        (await user.PostAsync("/api/admin/essays/delete-moved-notes", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var report = await (await OnAdmin().PostAsync("/api/admin/essays/delete-moved-notes", null, Ct))
            .Content.ReadFromJsonAsync<EssayNoteCleanupReportDto>(JsonOptions, Ct);
        report!.KeptNoteIds.ShouldContain(unreadable);
        report.KeptNoteIds.ShouldNotContain(same);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Notes.AnyAsync(x => x.Id == same, Ct)).ShouldBeFalse();
            (await db.Notes.AnyAsync(x => x.Id == written, Ct)).ShouldBeFalse();
            (await db.Notes.AnyAsync(x => x.Id == unreadable, Ct)).ShouldBeTrue();
            var kept = await db.Questions.SingleAsync(x => x.Id == question!.Id, Ct);
            kept.NoteId.ShouldBeNull();
        }

        // The essays are all there, the one written on keeps its new text
        var essays = await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct);
        essays!.Select(x => x.Title).OrderBy(x => x).ShouldBe(["Lik", "Skrevet videre"]);
        (await client.GetFromJsonAsync<EssayDto>($"/api/essays/{writtenEssay.Id}", JsonOptions, Ct))!.Draft.Text.ShouldBe("Starten, og mye mer skrevet i essays.");
    }

    [Fact]
    public async Task DeletingAMovedEssay_DeletesItsNote_SoItDoesNotComeBack()
    {
        var userId = Guid.NewGuid();
        var client = On(userId);
        var materialId = await CreateMaterialAsync(client);
        var noteId = await InsertEssayNoteAsync(userId, materialId, "Vekk", ["Denne vil jeg ikke ha."]);
        await MoveAsync();
        var essayId = (await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct))!.Single().Id;

        (await client.DeleteAsync($"/api/essays/{essayId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await MoveAsync();

        (await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct))!.ShouldBeEmpty();
        await using var scope = _factory.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notes.AnyAsync(x => x.Id == noteId, Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task LibraryTopics_AreManagedByTheAdminOnly()
    {
        await SeedTopicsAsync();
        var user = On();
        var admin = OnAdmin();
        var topic = new EssayPromptSaveDto
        {
            Title = "Min første jobb",
            Text = "Skriv om din første jobb.",
            Language = "nb",
            Level = "A2",
            TaskType = EssayTaskType.Description,
            MinWords = 60,
        };

        (await user.PostAsJsonAsync("/api/admin/essay-prompts", topic, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await user.GetAsync("/api/admin/essay-prompts", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await user.PostAsync("/api/admin/essays/migrate-notes", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var created = await (await admin.PostAsJsonAsync("/api/admin/essay-prompts", topic, JsonOptions, Ct))
            .Content.ReadFromJsonAsync<EssayPromptAdminDto>(JsonOptions, Ct);
        (await user.GetFromJsonAsync<List<EssayPromptDto>>("/api/essay-prompts?language=nb&level=A2", JsonOptions, Ct))!
            .ShouldContain(x => x.Id == created!.Id);

        topic.Title = "Min første arbeidsdag";
        topic.IsActive = false;
        (await admin.PutAsJsonAsync($"/api/admin/essay-prompts/{created!.Id}", topic, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await user.GetFromJsonAsync<List<EssayPromptDto>>("/api/essay-prompts?language=nb&level=A2", JsonOptions, Ct))!
            .ShouldNotContain(x => x.Id == created.Id);

        (await admin.DeleteAsync($"/api/admin/essay-prompts/{created.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetFromJsonAsync<List<EssayPromptAdminDto>>("/api/admin/essay-prompts?language=nb", JsonOptions, Ct))!
            .ShouldNotContain(x => x.Id == created.Id);

        // A shipped topic is switched off instead of deleted, or the next start would bring it back
        var shipped = (await admin.GetFromJsonAsync<List<EssayPromptAdminDto>>("/api/admin/essay-prompts?language=de", JsonOptions, Ct))!
            .First(x => x.SeedKey == "goethe-c1-letter-5");
        (await admin.DeleteAsync($"/api/admin/essay-prompts/{shipped.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetFromJsonAsync<List<EssayPromptAdminDto>>("/api/admin/essay-prompts?language=de", JsonOptions, Ct))!
            .Single(x => x.Id == shipped.Id).IsActive.ShouldBeFalse();

        // Bad topics are refused
        topic.Language = "xx";
        (await admin.PostAsJsonAsync("/api/admin/essay-prompts", topic, JsonOptions, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AiTopic_IsReturnedNotStored_AndCountsAsAnEssayTopic()
    {
        var host = _on.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAiProvider>();
            services.AddSingleton<IAiProvider, FakeTopicProvider>();
        }));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, Guid.NewGuid().ToString());

        var response = await client.PostAsJsonAsync("/api/ai/essay-topics",
            new EssayTopicGenerateDto { Language = "en-GB", Format = "Goethe/B1/Letter", TaskType = EssayTaskType.InformalLetter }, JsonOptions, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var topic = await response.Content.ReadFromJsonAsync<EssayTopicDto>(JsonOptions, Ct);
        topic!.Title.ShouldBe("Ein Brief an Lena");
        // The exam decides: German, B1, a letter of about 80 words in 20 minutes
        topic.Language.ShouldBe("de");
        topic.Level.ShouldBe("B1");
        topic.TaskType.ShouldBe(EssayTaskType.InformalLetter);
        topic.MinWords.ShouldBe(80);
        topic.TimeLimitMinutes.ShouldBe(20);
        FakeTopicProvider.Prompts.ShouldContain(x => x.Contains("Language of the task: German"));

        (await client.GetStringAsync("/api/ai/usage", Ct)).ShouldContain("EssayTopicGeneration");
        (await client.GetFromJsonAsync<List<EssayListItemDto>>("/api/essays", JsonOptions, Ct))!.ShouldBeEmpty();
    }

    private sealed class FakeTopicProvider : IAiProvider
    {
        public static readonly System.Collections.Concurrent.ConcurrentBag<string> Prompts = [];

        public string Name => "Anthropic";
        public bool IsConfigured => true;

        public Task<AiCompletion> CompleteAsync(AiRequest request, CancellationToken cancellationToken)
        {
            Prompts.Add(request.UserPrompt);
            return Task.FromResult(new AiCompletion
            {
                Text = """{"title":"Ein Brief an Lena","task":"Ihre Freundin Lena zieht um. Schreiben Sie ihr eine E-Mail."}""",
                Provider = Name,
                Model = "fake",
                InputTokens = 300,
                OutputTokens = 100,
            });
        }
    }
}

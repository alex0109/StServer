using Api.Common;
using Application.DTOs.Essay;
using Application.Interfaces;
using Application.Jobs;
using Domain.Utility.Admin;
using Domain.Utility.Essay;

namespace Api.Endpoints;

public static class EssayEndpoints
{
    public static void MapEssayEndpoints(this WebApplication app)
    {
        var essays = app.MapGroup("api/essays")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        essays.MapGet("/", List);
        essays.MapPost("/", Create);
        essays.MapGet("/{id:guid}", Get);
        essays.MapPatch("/{id:guid}", Update);
        essays.MapDelete("/{id:guid}", Delete);
        // Autosave of the draft being written; 409 with the server's copy when another tab saved first
        essays.MapPut("/{id:guid}/drafts/{draftId:guid}", SaveDraft);
        essays.MapPost("/{id:guid}/drafts", CreateDraft);
        essays.MapGet("/{id:guid}/drafts/{draftId:guid}", GetDraft);
        essays.MapPost("/{id:guid}/drafts/{draftId:guid}/exam", StartExam);
        essays.MapPost("/{id:guid}/drafts/{draftId:guid}/challenge", TakeChallenge);
        // Sends a draft for the red-pen review (AI, so the tighter limit); the client polls the review
        essays.MapPost("/{id:guid}/drafts/{draftId:guid}/review", Submit).RequireRateLimiting("ai");
        essays.MapGet("/{id:guid}/reviews/{reviewId:guid}", GetReview);
        // The corrected text read aloud: started once (paid), then polled for the link
        essays.MapPost("/{id:guid}/reviews/{reviewId:guid}/audio", StartAudio).RequireRateLimiting("ai");
        essays.MapGet("/{id:guid}/reviews/{reviewId:guid}/audio", GetAudio);
        // Mistakes become learning material
        essays.MapGet("/corrections/{correctionId:guid}/dictionary", PreviewWord);
        essays.MapPost("/corrections/{correctionId:guid}/dictionary", AddWord);
        essays.MapPost("/corrections/{correctionId:guid}/flashcard", MakeCard);
        essays.MapGet("/mistakes", Recurring);
        essays.MapGet("/stats", Stats);
        essays.MapPost("/mistakes/flashcards", RecurringCards);

        var prompts = app.MapGroup("api/essay-prompts")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        prompts.MapGet("/", ListPrompts);

        // Library topics and the move of essay notes, for the owner
        var admin = app.MapGroup("api/admin/essay-prompts")
            .RequireAuthorization(AdminAccess.Policy)
            .RequireRateLimiting("api");

        admin.MapGet("/", AdminList);
        admin.MapPost("/", AdminCreate);
        admin.MapPut("/{id:guid}", AdminUpdate);
        admin.MapDelete("/{id:guid}", AdminDelete);

        var migration = app.MapGroup("api/admin/essays")
            .RequireAuthorization(AdminAccess.Policy)
            .RequireRateLimiting("api");

        migration.MapPost("/migrate-notes", MigrateNotes);
        migration.MapGet("/migration-check", CheckMigration);
        // Deletes essay notes whose essay is verified; never undone, so it only runs when the owner asks
        migration.MapPost("/delete-moved-notes", DeleteMovedNotes);

        static async Task<IResult> List(IEssayService service, string? language = null, EssayStatus? status = null,
            EssayTaskType? taskType = null, Guid? materialId = null) =>
            TypedResults.Ok(await service.ListAsync(language, status, taskType, materialId));

        static async Task<IResult> Create(EssayCreateDto dto, IEssayService service)
        {
            var result = await service.CreateAsync(dto);
            return result is null ? TypedResults.NotFound() : TypedResults.Created($"/api/essays/{result.Id}", result);
        }

        static async Task<IResult> Get(Guid id, IEssayService service)
        {
            var result = await service.GetAsync(id);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> Update(Guid id, EssayUpdateDto dto, IEssayService service)
        {
            var result = await service.UpdateAsync(id, dto);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> Delete(Guid id, IEssayService service) =>
            await service.DeleteAsync(id) ? TypedResults.NoContent() : TypedResults.NotFound();

        static async Task<IResult> SaveDraft(Guid id, Guid draftId, EssayDraftSaveDto dto, IEssayService service)
        {
            var result = await service.SaveDraftAsync(id, draftId, dto);
            if (result is null) return TypedResults.NotFound();
            return result.Conflict is not null ? TypedResults.Conflict(result.Conflict) : TypedResults.Ok(result.Saved);
        }

        static async Task<IResult> CreateDraft(Guid id, IEssayService service)
        {
            var result = await service.CreateDraftAsync(id);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> Submit(Guid id, Guid draftId, IEssaySubmissionService service)
        {
            var result = await service.SubmitAsync(id, draftId);
            if (result is null) return TypedResults.NotFound();
            var (review, isNew) = result.Value;
            return isNew ? TypedResults.Accepted($"/api/essays/{id}/reviews/{review.Id}", review) : TypedResults.Ok(review);
        }

        static async Task<IResult> GetReview(Guid id, Guid reviewId, IEssaySubmissionService service)
        {
            var result = await service.GetReviewAsync(id, reviewId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> StartAudio(Guid id, Guid reviewId, IEssayAudioService service)
        {
            var result = await service.StartAsync(id, reviewId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> GetAudio(Guid id, Guid reviewId, IEssayAudioService service)
        {
            var result = await service.GetAsync(id, reviewId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> PreviewWord(Guid correctionId, IEssayLearningService service)
        {
            var result = await service.PreviewWordAsync(correctionId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> AddWord(Guid correctionId, CorrectionToDictionaryDto dto, IEssayLearningService service)
        {
            var result = await service.AddWordAsync(correctionId, dto);
            return result is null ? TypedResults.NotFound() : TypedResults.Created($"/api/dictionaries/entries/{result.EntryId}", result);
        }

        static async Task<IResult> MakeCard(Guid correctionId, IEssayLearningService service)
        {
            var result = await service.MakeCardAsync(correctionId);
            if (result is null) return TypedResults.NotFound();
            return result.Created ? TypedResults.Created($"/api/questions/{result.QuestionId}", result) : TypedResults.Ok(result);
        }

        static async Task<IResult> Stats(Application.Services.IEssayStatsService service, string? language = null, string? format = null) =>
            TypedResults.Ok(await service.GetAsync(language, format));

        static async Task<IResult> Recurring(IEssayLearningService service, string? language = null) =>
            TypedResults.Ok(await service.RecurringAsync(language));

        static async Task<IResult> RecurringCards(RecurringCardsRequestDto dto, IEssayLearningService service) =>
            TypedResults.Ok(await service.MakeRecurringCardsAsync(dto));

        static async Task<IResult> StartExam(Guid id, Guid draftId, IEssayService service)
        {
            var result = await service.StartExamAsync(id, draftId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> TakeChallenge(Guid id, Guid draftId, IEssayService service)
        {
            var result = await service.TakeChallengeAsync(id, draftId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> GetDraft(Guid id, Guid draftId, IEssayService service)
        {
            var result = await service.GetDraftAsync(id, draftId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> ListPrompts(IEssayPromptService service, string language, string? level = null) =>
            TypedResults.Ok(await service.ListAsync(language, level));

        static async Task<IResult> AdminList(IEssayPromptService service, string? language = null) =>
            TypedResults.Ok(await service.ListForAdminAsync(language));

        static async Task<IResult> AdminCreate(EssayPromptSaveDto dto, IEssayPromptService service)
        {
            var result = await service.CreateAsync(dto);
            return TypedResults.Created($"/api/admin/essay-prompts/{result.Id}", result);
        }

        static async Task<IResult> AdminUpdate(Guid id, EssayPromptSaveDto dto, IEssayPromptService service)
        {
            var result = await service.UpdateAsync(id, dto);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> AdminDelete(Guid id, IEssayPromptService service) =>
            await service.DeleteAsync(id) ? TypedResults.NoContent() : TypedResults.NotFound();

        static async Task<IResult> MigrateNotes(EssayNoteMigrationJob job, IAdminAudit audit)
        {
            var report = await job.Run();
            await audit.RecordAsync(AdminAction.MigrateEssayNotes, null, $"moved {report.Migrated}, copied again {report.Refreshed}");
            return TypedResults.Ok(report);
        }

        static async Task<IResult> CheckMigration(EssayNoteMigrationJob job) => TypedResults.Ok(await job.Check());

        static async Task<IResult> DeleteMovedNotes(EssayNoteCleanupJob job, IAdminAudit audit)
        {
            var report = await job.Run();
            await audit.RecordAsync(AdminAction.DeleteMovedEssayNotes, null, $"deleted {report.Deleted}, kept {report.Kept}");
            return TypedResults.Ok(report);
        }
    }
}

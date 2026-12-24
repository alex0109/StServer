using Application.DTOs.SentenceDrill;
using Application.Interfaces;
using Application.Services;
using Domain.Utility.SentenceDrill;

namespace Api.Endpoints;

public static class SentenceDrillEndpoints
{
    public static void MapSentenceDrillEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("api/sentence-drills")
            .RequireAuthorization();

        // Issuing a task uses no AI; only the check does, so only it carries the AI rate limit
        group.MapGet("/tasks", NextTask);
        group.MapPost("/checks", Check).RequireRateLimiting("ai");
        group.MapPost("/checks/{attemptId:guid}/corrections/{index:int}/card", MakeCard);

        static async Task<IResult> NextTask(ISentenceTaskService service, SentenceTaskType type, string? language = null, string? ruleCode = null) =>
            await service.NextAsync(type, language, ruleCode) is { } task ? TypedResults.Ok(task) : TypedResults.NoContent();

        static async Task<IResult> Check(SentenceDrillCheckRequestDto dto, ISentenceDrillService service, CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.CheckAsync(dto, cancellationToken));

        static async Task<IResult> MakeCard(Guid attemptId, int index, ISentenceDrillService service) =>
            await service.MakeCardAsync(attemptId, index) is { } card ? TypedResults.Ok(card) : TypedResults.NotFound();
    }
}

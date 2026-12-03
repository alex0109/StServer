using Application.DTOs.WordExercise;
using Application.Interfaces;

namespace Api.Endpoints;

public static class WordExerciseEndpoints
{
    public static void MapWordExerciseEndpoints(this WebApplication app)
    {
        // AI checks: the same per-user limits as other AI requests
        var group = app.MapGroup("api/dictionaries/flashcards")
            .RequireAuthorization()
            .RequireRateLimiting("ai");

        group.MapPost("/sessions/{sessionId:guid}/word-checks", Check);
        group.MapPost("/word-checks/{attemptId:guid}/corrections/{index:int}/card", MakeCard);

        static async Task<IResult> Check(Guid sessionId, WordCheckRequestDto dto, IWordExerciseService service, CancellationToken cancellationToken) =>
            await service.CheckAsync(sessionId, dto, cancellationToken) is { } result ? TypedResults.Ok(result) : TypedResults.NotFound();

        static async Task<IResult> MakeCard(Guid attemptId, int index, IWordExerciseService service) =>
            await service.MakeCardAsync(attemptId, index) is { } card ? TypedResults.Ok(card) : TypedResults.NotFound();
    }
}

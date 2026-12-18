using Application.DTOs.LevelTest;
using Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Api.Endpoints;

public static class LevelTestEndpoints
{
    // A guest's attempt is opened with the token from its start, sent in this header
    public const string TokenHeader = "X-Level-Test-Token";

    public static void MapLevelTestEndpoints(this WebApplication app)
    {
        var test = app.MapGroup("api/level-test")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        // The test itself needs no account: it is a way in for new people
        test.MapGet("/languages", (ILevelTestService service) => TypedResults.Ok(service.GetLanguages())).AllowAnonymous();
        test.MapPost("/attempts", Start).AllowAnonymous().RequireRateLimiting("level-test");
        test.MapGet("/attempts/{attemptId:guid}", Get).AllowAnonymous();
        test.MapPost("/attempts/{attemptId:guid}/answers", Answer).AllowAnonymous();

        // Keeping the result and the AI-checked writing part need one
        test.MapPost("/attempts/{attemptId:guid}/claim", Claim);
        test.MapPost("/attempts/{attemptId:guid}/writing", Writing).RequireRateLimiting("ai");
        test.MapGet("/levels", async (ILevelTestService service) => TypedResults.Ok(await service.GetMyLevelsAsync()));
        test.MapDelete("/levels/{language}", async (string language, ILevelTestService service) =>
            await service.DeleteMyLevelAsync(language) ? Results.NoContent() : Results.NotFound());

        static async Task<IResult> Start(LevelTestStartDto dto, ILevelTestService service) =>
            TypedResults.Ok(await service.StartAsync(dto));

        static async Task<IResult> Get(Guid attemptId, [FromHeader(Name = TokenHeader)] string? token, ILevelTestService service) =>
            TypedResults.Ok(await service.GetAsync(attemptId, token));

        static async Task<IResult> Answer(Guid attemptId, LevelTestAnswerDto dto, [FromHeader(Name = TokenHeader)] string? token,
            ILevelTestService service) =>
            TypedResults.Ok(await service.AnswerAsync(attemptId, token, dto));

        static async Task<IResult> Claim(Guid attemptId, [FromHeader(Name = TokenHeader)] string? token, ILevelTestService service) =>
            TypedResults.Ok(await service.ClaimAsync(attemptId, token));

        static async Task<IResult> Writing(Guid attemptId, LevelWritingSubmitDto dto, ILevelTestService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.SubmitWritingAsync(attemptId, dto, cancellationToken));
    }
}

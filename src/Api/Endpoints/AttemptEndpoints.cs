using Application.DTOs.Attempt;
using Application.DTOs.Result;
using Application.Interfaces;

namespace Api.Endpoints;

public static class AttemptEndpoints
{
    public static void MapAttemptEndpoints(this WebApplication app)
    {
        var assessmentGroup = app.MapGroup("api/attempts")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        assessmentGroup.MapGet("/m/{materialId:guid}", GetFinishedAttempts);
        assessmentGroup.MapGet("/{attemptId:guid}", GetAttempt);
        assessmentGroup.MapPost("/start", StartAttempt);
        assessmentGroup.MapPost("/{attemptId:guid}/answer", AnswerQuestion);
        assessmentGroup.MapPost("/{attemptId:guid}/finish", FinishAttempt);
        assessmentGroup.MapGet("/{attemptId:guid}/questions", GetQuestions);
        assessmentGroup.MapGet("/{attemptId:guid}/results", GetResults);
        assessmentGroup.MapPost("/{attemptId:guid}/results/{resultId:guid}/accept", AcceptAnswer);
        assessmentGroup.MapDelete("/{attemptId:guid}/results/{resultId:guid}/accept", UndoAccept);

        static async Task<IResult> AcceptAnswer(Guid attemptId, Guid resultId, IAttemptService service)
        {
            var result = await service.AcceptAnswerAsync(attemptId, resultId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> UndoAccept(Guid attemptId, Guid resultId, IAttemptService service)
        {
            var result = await service.UndoAcceptAsync(attemptId, resultId);
            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> GetFinishedAttempts(Guid materialId, IAttemptService service)
        {
            return TypedResults.Ok(await service.GetFinishedAttempts(materialId));
        }
        
        static async Task<IResult> GetAttempt(Guid attemptId, IAttemptService service)
        {
            var result = await service.GetAttempt(attemptId);

            if (result is null)
            {
                return TypedResults.NotFound();
            }

            return TypedResults.Ok(result);
        }

        static async Task<IResult> StartAttempt(StartAttemptDto attemptDto, IAttemptService service)
        {
            var result = await service.StartAttempt(attemptDto.AssessmentId, attemptDto.UseExamSettings, attemptDto.QuestionCount);

            if (result is null)
            {
                return TypedResults.NotFound();
            }

            return TypedResults.Created($"/api/attempts/{result}", result);
        }

        static async Task<IResult> AnswerQuestion(Guid attemptId, ResultRequestDto resultDto, IAttemptService service)
        {
            var result = await service.AnswerQuestion(attemptId, resultDto);

            return TypedResults.Ok(result);
        }

        static async Task<IResult> FinishAttempt(Guid attemptId, IAttemptService service)
        {
            var result = await service.FinishAttempt(attemptId);

            if (result is false)
            {
                return TypedResults.NotFound();
            }

            return TypedResults.Ok(result);
        }

        static async Task<IResult> GetQuestions(Guid attemptId, IAttemptService service)
        {
            var result = await service.GetQuestions(attemptId);

            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> GetResults(Guid attemptId, IAttemptService service)
        {
            var result = await service.GetResults(attemptId);

            if (result is null)
            {
                return TypedResults.NotFound();
            }

            return TypedResults.Ok(result);
        }
    }
}
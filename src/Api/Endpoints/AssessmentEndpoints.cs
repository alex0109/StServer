using Application.DTOs.Assessment;
using Application.Mappers;
using Application.Interfaces;

namespace Api.Endpoints;

public static class AssessmentEndpoints
{
    public static void MapAssessmentEndpoints(this WebApplication app)
    {
        var assessmentGroup = app.MapGroup("api/assessments")
            .RequireRateLimiting("api")
            .RequireAuthorization();

        // Every material gets its assessment when it is created, so there is no endpoint that makes one
        assessmentGroup.MapGet("/{assessmentId:guid}", GetAssessment);
        assessmentGroup.MapPut("/{assessmentId:guid}/settings", UpdateSettings);

        static async Task<IResult> UpdateSettings(Guid assessmentId, AssessmentSettingsDto settings, IAssessmentService service)
        {
            var result = await service.UpdateSettings(assessmentId, settings);

            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> GetAssessment(Guid assessmentId, IAssessmentService service)
        {
            var result = await service.GetAssessment(assessmentId);
            return TypedResults.Ok(result);
        }
    }
}
using Application.Interfaces;

namespace Api.Endpoints;

public static class MaterialHistoryEndpoints
{
    public static void MapMaterialHistoryEndpoints(this WebApplication app)
    {
        var historyGroup = app.MapGroup("api/materials")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        historyGroup.MapGet("/{materialId:guid}/history", GetHistory);
        historyGroup.MapGet("/{materialId:guid}/milestones", GetMilestones);

        // What this user may see of features behind a flag
        app.MapGet("api/features", GetFeatures)
            .RequireAuthorization()
            .RequireRateLimiting("api");

        static async Task<IResult> GetHistory(Guid materialId, IMaterialHistoryService service, DateOnly? from = null, DateOnly? to = null)
        {
            var result = await service.GetAsync(materialId, from, to);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static async Task<IResult> GetMilestones(Guid materialId, IMaterialHistoryService service, DateTime? since = null)
        {
            var result = await service.GetMilestonesAsync(materialId, since?.ToUniversalTime());

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static IResult GetFeatures(IMaterialHistoryService service)
        {
            var features = service.GetFeatures();
            return TypedResults.Ok(new Application.DTOs.MaterialHistory.FeaturesDto
            {
                MaterialHistory = features.MaterialHistory,
                ShareCards = features.ShareCards,
                // The essays section is always on; kept for clients that still ask
                Essays = true,
            });
        }
    }
}

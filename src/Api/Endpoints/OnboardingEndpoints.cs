using Application.DTOs.Onboarding;
using Application.Interfaces;
using Api.Common;

namespace Api.Endpoints;

public static class OnboardingEndpoints
{
    public static void MapOnboardingEndpoints(this WebApplication app)
    {
        var onboarding = app.MapGroup("api/onboarding")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        onboarding.MapGet("/", (IOnboardingService service) => Ok(service.GetAsync()));
        onboarding.MapPut("/", (OnboardingAnswersDto dto, IOnboardingService service) => Ok(service.SaveAsync(dto)));
        onboarding.MapGet("/recommendations", (IOnboardingService service) => Ok(service.GetRecommendationsAsync()));
        onboarding.MapPost("/setup", (OnboardingSetupDto dto, IOnboardingService service) => Ok(service.SetupAsync(dto)));
        onboarding.MapPost("/complete", (IOnboardingService service) => Ok(service.CompleteAsync()));
        onboarding.MapPost("/skip", (IOnboardingService service) => Ok(service.SkipAsync()));
        onboarding.MapPost("/dismiss-card", (IOnboardingService service) => Ok(service.DismissCardAsync()));

        // Counts only, for the owner
        app.MapGet("api/admin/onboarding/stats", (IOnboardingService service) => Ok(service.GetStatsAsync()))
            .RequireAuthorization(AdminAccess.Policy)
            .RequireRateLimiting("api");
    }

    private static async Task<IResult> Ok<T>(Task<T> result) => TypedResults.Ok(await result);
}

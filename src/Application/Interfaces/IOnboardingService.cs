using Application.DTOs.Onboarding;

namespace Application.Interfaces;

public interface IOnboardingService
{
    Task<OnboardingStateDto> GetAsync();
    Task<OnboardingStateDto> SaveAsync(OnboardingAnswersDto dto);
    Task<OnboardingRecommendationsDto> GetRecommendationsAsync();
    Task<OnboardingSetupResultDto> SetupAsync(OnboardingSetupDto dto);
    Task<OnboardingStateDto> CompleteAsync();
    Task<OnboardingStateDto> SkipAsync();
    Task<OnboardingStateDto> DismissCardAsync();
    Task<OnboardingStatsDto> GetStatsAsync();
}

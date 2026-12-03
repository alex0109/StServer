using Application.DTOs.Onboarding;
using Domain.Entities;

namespace Application.Interfaces;

public interface IOnboardingRepository
{
    Task<OnboardingProfile?> GetAsync(Guid userId);
    Task AddAsync(OnboardingProfile profile);
    Task<bool> HasMaterialsAsync(Guid userId);
    Task<bool> MaterialExistsAsync(Guid materialId, Guid userId);
    // Published library materials in this language, the most added first
    Task<List<LibraryItem>> GetLibraryItemsAsync(string language, int take);
    Task<OnboardingStatsDto> GetStatsAsync();
    Task SaveChangesAsync();
}

using Application.DTOs.MaterialHistory;

namespace Application.Interfaces;

public interface IMaterialHistoryService
{
    // Null when the material is not the user's or the feature is off for them
    Task<MaterialHistoryDto?> GetAsync(Guid materialId, DateOnly? from, DateOnly? to);

    // Evaluates the material first, so what was just reached is there; then the milestones awarded since the moment
    Task<MaterialMilestonesDto?> GetMilestonesAsync(Guid materialId, DateTime? since);

    FeaturesDto GetFeatures();
}

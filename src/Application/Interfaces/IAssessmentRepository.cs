using Domain.Entities;

namespace Application.Interfaces;

public interface IAssessmentRepository
{
    // Only the user's own assessment, by its id
    Task<Assessment?> GetAssessmentAsync(Guid assessmentId, Guid userId);
    
    Task AddAssessmentAsync(Assessment assessment);

    Task SaveChangesAsync();
}
using Application.DTOs.Assessment;

namespace Application.Interfaces;

public interface IAssessmentService
{
    Task<AssessmentResponseDto?> GetAssessment(Guid assessmentId);
    Task<AssessmentResponseDto?> UpdateSettings(Guid assessmentId, AssessmentSettingsDto settings);
}
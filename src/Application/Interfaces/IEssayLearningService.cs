using Application.DTOs.Essay;

namespace Application.Interfaces;

// Mistakes become learning material: words for the dictionary, cards for the review queue, recurring rules
public interface IEssayLearningService
{
    // Null when the correction is not the user's
    Task<CorrectionDictionaryPreviewDto?> PreviewWordAsync(Guid correctionId);

    Task<CorrectionWordAddedDto?> AddWordAsync(Guid correctionId, CorrectionToDictionaryDto dto);

    Task<CorrectionCardDto?> MakeCardAsync(Guid correctionId);

    Task<List<RecurringMistakeDto>> RecurringAsync(string? language);

    Task<RecurringCardsDto> MakeRecurringCardsAsync(RecurringCardsRequestDto dto);
}

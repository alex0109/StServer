using Application.MaterialHistory;
using Domain.Entities;

namespace Application.Interfaces;

// A material touched at a moment: rounded down to 15 minutes, which every time zone's midnight falls on
public sealed record TouchedMaterial(Guid UserId, Guid MaterialId, DateTime At);

public sealed record TouchedDay(Guid UserId, Guid MaterialId, DateOnly LocalDate);

public interface IMaterialHistoryRepository
{
    // All the user's events, every material, from (inclusive) to (exclusive), oldest first
    Task<List<MaterialActivityEvent>> GetUserActivityAsync(Guid userId, DateTime from, DateTime to);

    // All events of one material of the user, oldest first
    Task<List<MaterialActivityEvent>> GetMaterialActivityAsync(Guid userId, Guid materialId);

    // Active questions and words in use of the material, with their cards as they are now
    Task<List<MasteryItem>> GetMasteryItemsAsync(Guid materialId);

    // The whole FSRS log of the material's words and questions
    Task<List<ItemReview>> GetItemReviewsAsync(Guid materialId);

    // Materials with events written since the moment, and with attempts finished since then
    // (finishing schedules the answers, which moves mastery)
    Task<List<TouchedMaterial>> GetTouchedSinceAsync(DateTime since);

    // Day rows rebuilt since the moment: rebuilding them again catches an event that was undone
    Task<List<TouchedDay>> GetDaysUpdatedSinceAsync(DateTime since);

    // Insert or replace the day; a day with nothing on it is removed. Safe to run twice
    Task SaveDayAsync(Guid userId, Guid materialId, MaterialDay day, DateTime updatedAt);

    // Every stored day of the material, oldest first
    Task<List<MaterialDailyStat>> GetDaysAsync(Guid userId, Guid materialId);

    // Words that still exist, by id
    Task<List<DictionaryEntry>> GetWordsAsync(IReadOnlyCollection<Guid> entryIds);

    // Essays of the material that were checked, oldest first
    Task<List<Note>> GetCheckedEssaysAsync(Guid materialId);

    // Essays of the essays section in the material with a completed review: the latest review and the latest text
    Task<List<ReviewedEssayRow>> GetReviewedEssaysAsync(Guid materialId);
}

public sealed record ReviewedEssayRow(
    Guid EssayId,
    Guid? LegacyNoteId,
    string Title,
    DateTime CreatedAt,
    DateTime ReviewedAt,
    int Score,
    int Errors,
    string? Format,
    string? ExamResult,
    string Text);

using Domain.Utility.Milestone;

namespace Application.DTOs.MaterialHistory;

// History of one material for its owner. Plain data, the same for the web and a future mobile app
public class MaterialHistoryDto
{
    public required Guid MaterialId { get; init; }
    // The user's today and the range the days are for, all in the user's calendar
    public required DateOnly Today { get; init; }
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }
    // When this user's activity started being recorded; older history was rebuilt and may miss things
    public DateTime? RecordedSince { get; init; }
    // Some of the history was rebuilt from before the recording: show "history since …"
    public required bool IsPartial { get; init; }

    public required MaterialHistorySummaryDto Summary { get; init; }
    // Only days with something done, oldest first; today is computed live
    public required List<MaterialHistoryDayDto> Days { get; init; }
    // Newest first
    public required List<MilestoneDto> Timeline { get; init; }
    public required List<HardWordDto> HardestWords { get; init; }
    public required EssayEvolutionDto Essays { get; init; }
    public required WreathDto Wreath { get; init; }
}

// All time, today included
public class MaterialHistorySummaryDto
{
    public required int ActiveSeconds { get; init; }
    public required int Sessions { get; init; }
    public required int ActiveDays { get; init; }
    public required int QuestionsAnswered { get; init; }
    public required int QuestionsCorrect { get; init; }
    public required int CardsReviewed { get; init; }
    public required int CardsRemembered { get; init; }
    public required int WordsAdded { get; init; }
    public required int WordsLearned { get; init; }
    public required int EssaysChecked { get; init; }
    // Now, 0 to 100
    public required double MasteryPercent { get; init; }
    // Days in a row on this material, counting yesterday while today is not over
    public required int CurrentStreakDays { get; init; }
    public required int LongestStreakDays { get; init; }
    public DateOnly? FirstStudiedOn { get; init; }
    public DateOnly? LastStudiedOn { get; init; }
}

public class MaterialHistoryDayDto
{
    public required DateOnly Date { get; init; }
    public required int Events { get; init; }
    public required int ActiveSeconds { get; init; }
    public required int Sessions { get; init; }
    public required int QuestionsAnswered { get; init; }
    public required int QuestionsCorrect { get; init; }
    public required int CardsReviewed { get; init; }
    public required int CardsRemembered { get; init; }
    public required int WordsAdded { get; init; }
    public required int WordsLearned { get; init; }
    public required int EssaysChecked { get; init; }
    public required double MasteryPercent { get; init; }
}

public class MilestoneDto
{
    public required Guid Id { get; init; }
    public required MilestoneType Type { get; init; }
    public required int Threshold { get; init; }
    public required DateTime AchievedAt { get; init; }
    // Reached before the history was recorded live: not offered for sharing
    public required bool IsBackfilled { get; init; }
    public required DateTime AwardedAt { get; init; }
}

public class HardWordDto
{
    public required Guid EntryId { get; init; }
    public required string Term { get; init; }
    public required string Translation { get; init; }
    public required int Misses { get; init; }
    public required int Answers { get; init; }
}

// The first essay of the material next to the latest one; Latest is null while there is only one
public class EssayEvolutionDto
{
    public EssaySnapshotDto? First { get; init; }
    public EssaySnapshotDto? Latest { get; init; }
}

public class EssaySnapshotDto
{
    // The note it was written as; for an essay of the essays section, the note it moved from or its own id
    public required Guid NoteId { get; init; }
    // Set for essays of the essays section
    public Guid? EssayId { get; init; }
    public required string Title { get; init; }
    public required DateTime WrittenAt { get; init; }
    public required DateTime CheckedAt { get; init; }
    // Of the text as it is now
    public required int WordCount { get; init; }
    public required int UniqueWords { get; init; }
    // Of its last check, 0 to 100
    public required int Score { get; init; }
    public required int Errors { get; init; }
    // Set for essays written for an exam; the general check has none
    public string? Format { get; init; }
    public string? ExamResult { get; init; }
}

public class WreathDto
{
    public required int Leaves { get; init; }
    public required int MaxLeaves { get; init; }
    public required bool IsClosed { get; init; }
    public required bool HasGoldLeaf { get; init; }
}

// What a client asks for right after a session: milestones awarded since, and the wreath they grew
public class MaterialMilestonesDto
{
    public required List<MilestoneDto> Milestones { get; init; }
    public required WreathDto Wreath { get; init; }
}

public class FeaturesDto
{
    public required bool MaterialHistory { get; init; }
    public required bool ShareCards { get; init; }
    public bool Essays { get; init; }
}

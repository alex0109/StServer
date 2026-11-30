using Domain.Utility.Essay;

namespace Application.DTOs.Essay;

// Where a word from a correction would go, and whether the user already has it
public class CorrectionDictionaryPreviewDto
{
    public required string Term { get; init; }
    public string? Language { get; init; }
    public ExistingWordDto? Existing { get; init; }
    // The essay's material, or the "From my essays" material of the language (made on the first word)
    public Guid? MaterialId { get; init; }
    public required string MaterialTitle { get; init; }
    public required bool CreatesMaterial { get; init; }
    public required List<DictionaryChoiceDto> Dictionaries { get; init; }
}

public class ExistingWordDto
{
    public required Guid EntryId { get; init; }
    public required string Term { get; init; }
    public required string Translation { get; init; }
    public required Guid DictionaryId { get; init; }
    public required string DictionaryTitle { get; init; }
    public required Guid MaterialId { get; init; }
    public required string MaterialTitle { get; init; }
}

public class DictionaryChoiceDto
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
}

public class CorrectionToDictionaryDto
{
    public string Term { get; set; } = "";
    public string Translation { get; set; } = "";
    // One of the target material's dictionaries; none: its first one, or a new one
    public Guid? DictionaryId { get; set; }
}

public class CorrectionWordAddedDto
{
    public required Guid EntryId { get; init; }
    public required Guid DictionaryId { get; init; }
    public required Guid MaterialId { get; init; }
    public required string MaterialTitle { get; init; }
}

public class CorrectionCardDto
{
    public required Guid QuestionId { get; init; }
    public required Guid MaterialId { get; init; }
    public required string MaterialTitle { get; init; }
    // False when a card from this correction already existed
    public required bool Created { get; init; }
}

// A rule the user keeps breaking: in this many of their last essays of the language
public class RecurringMistakeDto
{
    public required string Language { get; init; }
    public required string RuleCode { get; init; }
    public required EssayCorrectionCategory Category { get; init; }
    public required int Essays { get; init; }
    public required int Window { get; init; }
    public required DateTime LastSeenAt { get; init; }
    public required List<RecurringExampleDto> Examples { get; init; }
}

public class RecurringExampleDto
{
    public required Guid CorrectionId { get; init; }
    public required Guid EssayId { get; init; }
    public required string Original { get; init; }
    public required string Suggestion { get; init; }
    public required string Explanation { get; init; }
}

public class RecurringCardsRequestDto
{
    public string Language { get; set; } = "";
    public string RuleCode { get; set; } = "";
}

public class RecurringCardsDto
{
    public required int Created { get; init; }
    public required int Existing { get; init; }
    public Guid? MaterialId { get; init; }
}

public class EssayAudioDto
{
    public required Domain.Utility.Essay.EssayAudioStatus Status { get; init; }
    // A short-lived link to the private recording, when it is ready
    public string? Url { get; init; }
}

// Essays over time: scores per criterion of every completed review, how many essays, the mistakes that come most
public class EssayStatsDto
{
    public required int Essays { get; init; }
    public required int ReviewedEssays { get; init; }
    public required List<EssayLanguageCountDto> Languages { get; init; }
    public required List<EssayScorePointDto> Points { get; init; }
    public required List<EssayMistakeTrendDto> TopMistakes { get; init; }
}

public record EssayLanguageCountDto(string Language, int Essays);

public class EssayScorePointDto
{
    public required Guid ReviewId { get; init; }
    public required Guid EssayId { get; init; }
    public required string Language { get; init; }
    public string? Format { get; init; }
    public required DateTime ReviewedAt { get; init; }
    public required int Score { get; init; }
    public string? ExamResult { get; init; }
    public required Dictionary<string, int> Criteria { get; init; }
}

// A rule over the last 90 days, and its last 30 days against the 30 before, to show the trend
public class EssayMistakeTrendDto
{
    public required string RuleCode { get; init; }
    public required EssayCorrectionCategory Category { get; init; }
    public required int Total { get; init; }
    public required int Last30Days { get; init; }
    public required int Previous30Days { get; init; }
}

using Domain.Utility.Admin;
using Domain.Utility.Ai;
using Domain.Utility.Podcast;

namespace Application.DTOs.Admin;

public record AdminMeDto(Guid UserId, string? Email, string AssuranceLevel);

public record AdminAuditEntryDto(
    Guid Id, Guid AdminUserId, AdminAction Action, Guid? TargetId, string? Details, string? Ip, string? UserAgent, DateTime CreatedAt);

// Users are everyone the app has seen: they created something, studied or used AI
public record AdminUsersDto(int Total, int ActiveToday, int Active7Days, int Active30Days, int New7Days, int New30Days);

public record AdminContentDto(
    int Materials, int Notes, int Questions, int Dictionaries, int Words, int Tags,
    int FinishedAttempts, int FlashcardReviews, int ActiveShares);

public record AdminLibraryDto(int Published, int PendingRequests, int Imports, int RequestsLast30Days);

public record AdminFeedbackDto(int ThisMonth, int LastMonth);

// One UTC day of activity
public record AdminDayDto(
    DateOnly Date, int ActiveUsers, int NewUsers, int FinishedAttempts, int FlashcardReviews, int NewMaterials, int AiRequests);

public record AdminOverviewDto(
    AdminUsersDto Users,
    AdminContentDto Content,
    AdminLibraryDto Library,
    AdminFeedbackDto Feedback,
    List<AdminDayDto> Days,
    DateTime GeneratedAt);

// ManualAccepts30: open answers users accepted after the check said no; many of them means
// the fuzzy or AI threshold is too strict
public record AdminAiTotalsDto(
    long AllTime, int Today, int Last7Days, int Last30Days, int ThisMonth,
    int FailedLast30Days, double AveragePerDay30, double AveragePerActiveUser30, int AiUsers30,
    int ManualAccepts30 = 0);

public record AdminAiTokensDto(long InputLast30Days, long OutputLast30Days, long InputThisMonth, long OutputThisMonth);

// Estimates in USD from AiPricing; requests of models without a price are counted, not priced
public record AdminAiCostDto(
    decimal Today, decimal Last7Days, decimal Last30Days, decimal ThisMonth, decimal AllTime,
    decimal AveragePerRequest30, int UnpricedRequests30, string? PricesCheckedOn);

public record AdminAiFeatureDto(AiFeature Feature, int Requests, int Failed, decimal Cost);

public record AdminAiModelDto(string Provider, string Model, int Requests, int Failed, long InputTokens, long OutputTokens, decimal? Cost);

public record AdminAiDayDto(DateOnly Date, int Requests, int Failed, decimal Cost);

public record AdminAiUserDto(Guid UserId, int Requests, decimal Cost, string? Email = null);

public record AdminAiStatsDto(
    AdminAiTotalsDto Totals,
    AdminAiTokensDto Tokens,
    AdminAiCostDto Cost,
    List<AdminAiFeatureDto> ByFeature,
    List<AdminAiModelDto> ByModel,
    List<AdminAiDayDto> Days,
    List<AdminAiUserDto> TopUsers,
    DateTime GeneratedAt);

// Raw rows the AI statistics are built from, already grouped by the database
public record AiUsageGroupRow(DateOnly Date, AiFeature Feature, string? Provider, string? Model, Guid UserId, AiUsageStatus Status, int Requests, long InputTokens, long OutputTokens);

public record AiMonthlyRow(string Provider, string Model, int Requests, int Failed, long InputTokens, long OutputTokens);

// Raw material for the overview, counted by the database
public record AdminOverviewRaw(
    Dictionary<Guid, DateTime> FirstSeen,
    List<(Guid UserId, DateOnly Day)> ActiveDays,
    AdminContentDto Content,
    AdminLibraryDto Library,
    AdminFeedbackDto Feedback,
    Dictionary<DateOnly, int> FinishedAttemptsByDay,
    Dictionary<DateOnly, int> ReviewsByDay,
    Dictionary<DateOnly, int> NewMaterialsByDay,
    Dictionary<DateOnly, int> AiRequestsByDay);

// Podcasts in the database now. Failed includes recordings that stopped answering;
// StorageBytes counts every stored file, also the old one a failed re-recording kept
public record AdminPodcastLibraryDto(
    int Total, int Ready, int Generating, int Failed, double ReadySeconds, double AverageSeconds, long StorageBytes);

// Voice recordings from the speech log: deleted and replaced podcasts still count
public record AdminPodcastRecordingsDto(
    int AllTime, int Today, int Last7Days, int Last30Days, int ThisMonth, int FailedLast30Days,
    long CharactersLast30Days, long CharactersThisMonth, long CharactersAllTime);

// Estimates in USD: voices by spoken characters (null without a price), scripts from the AI
// log. AveragePerPodcast30 is everything spent divided by the recordings that succeeded
public record AdminPodcastCostDto(
    decimal? VoicesLast30Days, decimal? VoicesThisMonth, decimal? VoicesAllTime,
    decimal ScriptsLast30Days, decimal ScriptsThisMonth,
    decimal? AveragePerPodcast30, decimal? SpeechPerMillionCharacters);

public record AdminPodcastDayDto(DateOnly Date, int Recordings, int Failed, long Characters, decimal Cost);

public record AdminPodcastLanguageDto(string Language, int Podcasts);

public record AdminPodcastItemDto(
    Guid Id, Guid UserId, string Language, PodcastStatus Status, double DurationSeconds, long AudioSize,
    string? Error, DateTime CreatedAt, DateTime UpdatedAt);

public record AdminPodcastStatsDto(
    AdminPodcastLibraryDto Podcasts,
    AdminPodcastRecordingsDto Recordings,
    AdminPodcastCostDto Cost,
    List<AdminPodcastDayDto> Days,
    List<AdminPodcastLanguageDto> Languages,
    List<AdminPodcastItemDto> Recent,
    List<AdminPodcastItemDto> Failures,
    DateTime GeneratedAt);

// Raw podcast numbers, counted by the database; statuses in the lists are as stored
public record AdminPodcastRaw(
    int Ready, int Generating, int Failed, double ReadySeconds, long StorageBytes,
    List<AdminPodcastLanguageDto> Languages,
    List<AdminPodcastItemDto> Recent,
    List<AdminPodcastItemDto> Failures);

// Speech log grouped by day and outcome; totals come with a default date
public record SpeechUsageGroupRow(DateOnly Date, bool Succeeded, int Recordings, long Characters);

// What share cards bring: sign-ups that came by a card's "join" link, and the cards behind them
public record AdminReferralStatsDto(
    int SignUps,
    int SignUpsLast30Days,
    int Cards,
    int ActiveCards,
    int CardsLast30Days,
    // The last 12 weeks, oldest first; weeks start on Monday (UTC)
    List<AdminReferralWeekDto> Weeks,
    // Users whose links brought the most sign-ups
    List<AdminReferrerDto> TopReferrers);

public record AdminReferralWeekDto(DateOnly WeekStart, int SignUps, int Cards);

public record AdminReferrerDto(Guid UserId, string? Nickname, int SignUps, int Cards);

// Raw rows for the referral stats; the service groups them
public record AdminReferralRaw(
    List<DateTime> SignUpTimes,
    List<DateTime> CardTimes,
    int ActiveCards,
    List<AdminReferrerDto> TopReferrers);


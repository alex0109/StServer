using Application.DTOs.Statistics;

namespace Application.DTOs.Notification;

// DueQuestions defaults to 0 for reminders saved before questions had repetition
// DaysAway: days in a row without study before today; the reminder's tone follows it
public record DailyReviewData(int DueWords, int NewWords, List<DictionaryDueDto> Dictionaries, int DueQuestions = 0, int DaysAway = 0);

// Groups: collective groups still waiting for the user today; the reminder goes out for them even without
// a streak of the user's own (StreakDays 0)
public record StreakAtRiskData(int StreakDays, List<GroupWaitingData>? Groups = null);

public record GroupWaitingData(Guid GroupId, string Name, int Active, int Expected, int Streak);

// A group's yesterday as one line of the morning digest. Only what happened is set
public record GroupDigestItem(
    Guid GroupId,
    string Name,
    // Nicknames of those who joined yesterday
    List<string> Joined,
    // Collective groups: the streak after yesterday, and whether yesterday kept it
    int? GroupStreak,
    bool? GroupStreakKept,
    // The user's place this week after yesterday, and how many places up (+) or down (-) yesterday moved it
    int? Rank,
    int? RankChange);

public record GroupDigestData(List<GroupDigestItem> Groups);

public record WeeklyRankingItem(Guid GroupId, string Name, int Rank, int Members, int Points, string? Leader);

public record NudgeData(Guid GroupId, string GroupName, string From, Domain.Utility.Group.NudgePhrase Phrase);

public record WeeklyRankingData(string From, string To, List<WeeklyRankingItem> Groups);

public record WeakTopicData(string Name, double Accuracy, int Answers);

public record WeeklyDigestData(
    string From,
    string To,
    int StudyDays,
    int StreakDays,
    int Attempts,
    int Answers,
    double? Accuracy,
    double? PreviousAccuracy,
    double? AverageScore,
    int Reviews,
    List<WeakTopicData> WeakestTopics)
{
    public bool HasActivity => StudyDays > 0 || Attempts > 0 || Reviews > 0;
}

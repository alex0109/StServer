namespace Domain.Utility.Notification;

public enum NotificationType
{
    // Morning: words waiting for review today
    DailyReview = 1,
    // Evening: the streak ends unless the user studies today
    StreakAtRisk = 2,
    // Monday: summary of the previous week
    WeeklyDigest = 3,
    // Morning, for members of groups: what happened in their groups yesterday, one for all groups
    GroupDigest = 4,
    // Monday, for members of groups: last week's places, one for all groups
    WeeklyRanking = 5,
    // A phrase a group member sent: one per sender a day
    Nudge = 6,
}

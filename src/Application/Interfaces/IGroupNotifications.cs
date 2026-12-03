using Application.DTOs.Notification;

namespace Application.Interfaces;

// One line of /streak for a group
public sealed record GroupStreakLine(string Name, bool Collective, int Streak, int Active, int Expected, bool StudiedToday);

// What reminders say about the user's groups. Every answer covers all of the user's groups at once,
// so a user in many groups still gets one message
public interface IGroupNotifications
{
    // Yesterday in the user's groups; null when nothing happened in any of them
    Task<GroupDigestData?> DigestAsync(Guid userId);
    // Last week's places; null when no group had any study
    Task<WeeklyRankingData?> WeeklyAsync(Guid userId);
    // Collective groups where the user counts today and hasn't studied yet
    Task<List<GroupWaitingData>> WaitingAsync(Guid userId);
    Task<List<GroupStreakLine>> StreaksAsync(Guid userId);
    // Checked again right before sending: a group left or ended since is not talked about
    Task<HashSet<Guid>> ActiveGroupIdsAsync(Guid userId);
}

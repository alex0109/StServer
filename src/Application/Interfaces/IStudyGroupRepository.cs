using Domain.Entities;
using Domain.Utility.Material;

namespace Application.Interfaces;

// A member as others see them: the nickname, never the email or the user's id
public sealed record GroupMemberView(
    Guid MemberId, Guid UserId, string? Nickname, Guid? MaterialId, DateTime JoinedAt, DateTime? LeftAt, DateTime? RemovedAt)
{
    public bool IsActive => LeftAt is null && RemovedAt is null;
}

public interface IStudyGroupRepository
{
    // With its members
    Task<StudyGroup?> GetAsync(Guid groupId);
    // Without members: joining reads them under the group's lock
    Task<StudyGroup?> GetByTokenAsync(string inviteToken);
    Task<GroupMember?> GetMemberAsync(Guid groupId, Guid userId);
    Task<int> CountActiveMembersAsync(Guid groupId);
    Task AddMemberAsync(GroupMember member);
    // Active groups the user is an active member of, with their members
    Task<List<StudyGroup>> ListForUserAsync(Guid userId);
    Task<int> CountOwnedActiveAsync(Guid userId);
    Task AddAsync(StudyGroup group);

    Task<List<GroupMemberView>> GetMemberViewsAsync(Guid groupId);
    Task<string?> GetNicknameAsync(Guid userId);

    // Another active group of the user on the same source keeps their copy following it
    Task<bool> HasOtherActiveMembershipAsync(Guid userId, SyncSourceType type, Guid sourceId, Guid exceptGroupId);
    // The copy stops following and keeps what it has; false when it wasn't following
    Task<bool> FreezeCopyAsync(Guid materialId, DateTime now);

    // The owner's material with everything a snapshot takes, whoever owns it
    Task<Material?> GetMaterialForSnapshotAsync(Guid materialId);
    Task<Material?> GetOwnMaterialAsync(Guid materialId, Guid userId);
    // The user's copy that follows this source, frozen or not, newest first
    Task<Material?> FindFollowingCopyAsync(Guid userId, SyncSourceType type, Guid sourceId);
    Task<string?> GetMaterialTitleAsync(Guid materialId);

    Task<MaterialSourceSnapshot?> GetSourceSnapshotAsync(Guid materialId);
    Task AddSourceSnapshotAsync(MaterialSourceSnapshot snapshot);

    // Sources of active groups on own materials, for the job that keeps their copies current
    Task<List<Guid>> GetActiveMaterialSourceIdsAsync();
    Task<List<StudyGroup>> GetActiveBySourceAsync(SyncSourceType type, Guid sourceId);

    // Study events (answers, reviews, cards, checked essays) of these materials since the moment
    Task<List<Application.MaterialHistory.ActivityPoint>> GetStudyEventsAsync(IReadOnlyCollection<Guid> materialIds, DateTime fromUtc);
    // Days with study of these materials, each in its user's own time zone, from the daily stats
    Task<List<(Guid MaterialId, DateOnly Date)>> GetStudyDaysAsync(
        IReadOnlyCollection<Guid> userIds, IReadOnlyCollection<Guid> materialIds, DateOnly from);
    // The latest mastery of each material, 0 to 100
    Task<Dictionary<Guid, double>> GetLatestMasteryAsync(IReadOnlyCollection<Guid> userIds, IReadOnlyCollection<Guid> materialIds);
    Task<Dictionary<Guid, string?>> GetTimeZonesAsync(IReadOnlyCollection<Guid> userIds);

    Task<List<GroupDay>> GetGroupDaysAsync(Guid groupId, DateOnly from);
    Task<DateOnly?> GetLastGroupDayAsync(Guid groupId);
    // False when the day is already there: a finished day is written once
    Task<bool> TryAddGroupDayAsync(GroupDay day);
    Task<List<StudyGroup>> GetActiveWithMembersAsync();

    // Nudges: to whom the user sent one on this day, how many, who turned them off
    Task<HashSet<Guid>> GetNudgedAsync(Guid fromUserId, DateOnly date);
    Task<int> CountNudgesSentAsync(Guid fromUserId, DateOnly date);
    Task<HashSet<Guid>> GetNudgesOffAsync(IReadOnlyCollection<Guid> userIds);
    // False when this pair already has one for the day
    Task<bool> TryAddNudgeAsync(GroupNudge nudge);
    Task<bool> HasActiveTelegramAsync(Guid userId);
    Task<int> DeleteNudgesBeforeAsync(DateTime before);

    Task SaveChangesAsync();
}

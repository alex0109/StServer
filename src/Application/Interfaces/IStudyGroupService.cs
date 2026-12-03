using Application.DTOs.Group;

namespace Application.Interfaces;

// Null answers mean "not found": a group the caller isn't in looks the same as one that doesn't exist
public interface IStudyGroupService
{
    Task<GroupDto> CreateAsync(GroupCreateDto dto);
    Task<List<GroupSummaryDto>> ListAsync();
    Task<GroupDto?> GetAsync(Guid groupId);
    Task<GroupDto?> UpdateAsync(Guid groupId, GroupUpdateDto dto);
    Task<GroupDto?> RegenerateInviteAsync(Guid groupId);
    Task<GroupDto?> RemoveMemberAsync(Guid groupId, Guid memberId);
    Task<GroupDto?> RestoreMemberAsync(Guid groupId, Guid memberId);
    Task<bool> LeaveAsync(Guid groupId);
    // A fixed phrase to another member who hasn't studied today; the group as the sender sees it after
    Task<GroupDto?> NudgeAsync(Guid groupId, Guid memberId, Domain.Utility.Group.NudgePhrase phrase);
    Task<bool> DeleteAsync(Guid groupId);

    Task<GroupInviteDto?> PreviewInviteAsync(string token);
    Task<GroupDto?> JoinAsync(string token, string? nickname = null);

    // The job: copies of groups on own materials catch up with the owner's changes; ended sources end their groups
    Task SyncSourcesAsync(CancellationToken ct = default);

    // The job: finished days of every group are written, and modes chosen for today start
    Task CloseDaysAsync(CancellationToken ct = default);
}

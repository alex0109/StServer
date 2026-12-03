using Application.Constants;
using Application.DTOs.Group;
using Application.DTOs.Notification;
using Application.Exceptions;
using Application.Groups;
using Application.Interfaces;
using Application.Library;
using Application.Statistics;
using Application.Sync;
using Domain.Entities;
using Domain.Utility.Group;
using Domain.Utility.Library;
using Domain.Utility.Material;
using Domain.Utility.Notification;
using Microsoft.Extensions.Logging;

namespace Application.Services;

// Groups around one material, joined only by link. Members study their own copy: a library copy for a library
// material, a locked copy following the owner's material otherwise. Nothing of a member's progress is ever
// deleted by the group: leaving, removal or the group's end only stop their copy from following
public class StudyGroupService : IStudyGroupService
{
    private readonly IStudyGroupRepository _groups;
    private readonly ILibraryRepository _library;
    private readonly IMaterialRepository _materials;
    private readonly ILimitLock _locks;
    private readonly IContentLimits _limits;
    private readonly IUserContext _user;
    private readonly IUserTimeZoneProvider _timeZones;
    private readonly MaterialSourcePublisher _publisher;
    private readonly ICopySyncService _copySync;
    private readonly CopySyncOptions _copySyncOptions;
    private readonly GroupsOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<StudyGroupService> _logger;
    private readonly IUserProfileService? _profiles;
    private readonly GroupStandings _standings;
    private readonly INotificationRepository? _notifications;
    private readonly ITelegramJobs? _telegramJobs;

    public StudyGroupService(
        IStudyGroupRepository groups,
        ILibraryRepository library,
        IMaterialRepository materials,
        ILimitLock locks,
        IContentLimits limits,
        IUserContext user,
        IUserTimeZoneProvider timeZones,
        MaterialSourcePublisher publisher,
        ICopySyncService copySync,
        CopySyncOptions copySyncOptions,
        GroupsOptions options,
        TimeProvider time,
        ILogger<StudyGroupService> logger,
        GroupStandings standings,
        IUserProfileService? profiles = null,
        INotificationRepository? notifications = null,
        ITelegramJobs? telegramJobs = null)
    {
        _notifications = notifications;
        _telegramJobs = telegramJobs;
        _standings = standings;
        _profiles = profiles;
        _groups = groups;
        _library = library;
        _materials = materials;
        _locks = locks;
        _limits = limits;
        _user = user;
        _timeZones = timeZones;
        _publisher = publisher;
        _copySync = copySync;
        _copySyncOptions = copySyncOptions;
        _options = options;
        _time = time;
        _logger = logger;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    // The phrase as its name, so the app reads it without a table of numbers
    private static readonly System.Text.Json.JsonSerializerOptions NudgeJson = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public async Task<GroupDto> CreateAsync(GroupCreateDto dto)
    {
        var userId = _user.UserId;
        if (!Enum.IsDefined(dto.StreakMode)) throw new BadRequestException("Unknown streak mode");
        await RequireNicknameAsync(userId, dto.Nickname);

        var material = await _groups.GetOwnMaterialAsync(dto.MaterialId, userId)
                       ?? throw new KeyNotFoundException("Material not found");
        var (type, sourceId) = SourceOf(material);

        var title = material.Title;
        if (type == SyncSourceType.Library)
        {
            var item = await _library.GetItemAsync(sourceId);
            if (item is not { Status: LibraryItemStatus.Published })
                throw new ConflictException("The library material is no longer published");
            title = item.Title;
        }

        var name = GroupRules.NormalizeName(dto.Name, title);
        var now = Now;
        var timeZone = await _timeZones.GetAsync(userId);

        StudyGroup group;
        await using (var lockScope = await _locks.AcquireAsync(LimitScope.Groups, userId))
        {
            if (await _groups.CountOwnedActiveAsync(userId) >= _options.MaxOwnedGroups)
                throw new GroupRefusedException(GroupRefusal.TooManyGroups, $"At most {_options.MaxOwnedGroups} groups can be owned at once");

            group = new StudyGroup
            {
                Id = Guid.NewGuid(),
                OwnerUserId = userId,
                Name = name,
                SourceType = type,
                SourceId = sourceId,
                StreakMode = dto.StreakMode,
                TimeZone = timeZone.Id,
                InviteToken = GroupRules.NewInviteToken(),
                MaxMembers = MaxMembersFor(dto.StreakMode),
                CreatedAt = now,
            };
            group.Members.Add(new GroupMember
            {
                Id = Guid.NewGuid(),
                GroupId = group.Id,
                UserId = userId,
                MaterialId = material.Id,
                JoinedAt = now,
            });

            await _groups.AddAsync(group);
            await _groups.SaveChangesAsync();
            await lockScope.CommitAsync();
        }

        // Ready before the first member opens the link
        if (type == SyncSourceType.Material) await _publisher.PublishAsync(sourceId);

        return await ToDtoAsync(group, userId);
    }

    public async Task<List<GroupSummaryDto>> ListAsync()
    {
        var userId = _user.UserId;
        var result = new List<GroupSummaryDto>();

        foreach (var group in await _groups.ListForUserAsync(userId))
        {
            var me = group.Members.First(x => x.UserId == userId && x.IsActive);
            var views = await _groups.GetMemberViewsAsync(group.Id);
            var standing = await _standings.ComputeAsync(group, views);
            var ranked = Ranked(views, standing);
            var mine = standing.Members.GetValueOrDefault(me.Id);

            result.Add(new GroupSummaryDto
            {
                Id = group.Id,
                Name = group.Name,
                MaterialTitle = await TitleOfAsync(group),
                MyMaterialId = me.MaterialId,
                IsFromLibrary = group.SourceType == SyncSourceType.Library,
                MemberCount = group.Members.Count(x => x.IsActive),
                IsOwner = group.OwnerUserId == userId,
                StreakMode = standing.Mode,
                StudiedToday = mine?.StudiedToday ?? false,
                MyStreak = mine?.Streak ?? 0,
                MyRank = ranked.FindIndex(x => x.MemberId == me.Id) + 1,
                Collective = Collective(standing),
            });
        }

        return result;
    }

    public async Task<GroupDto?> GetAsync(Guid groupId)
    {
        var group = await MemberGroupAsync(groupId);
        return group is null ? null : await ToDtoAsync(group, _user.UserId);
    }

    public async Task<GroupDto?> UpdateAsync(Guid groupId, GroupUpdateDto dto)
    {
        var group = await OwnedGroupAsync(groupId);
        if (group is null) return null;

        if (dto.Name is not null) group.Name = GroupRules.NormalizeName(dto.Name, group.Name);

        ApplyPendingMode(group);
        if (dto.StreakMode is { } mode)
        {
            if (!Enum.IsDefined(mode)) throw new BadRequestException("Unknown streak mode");

            if (mode == group.StreakMode)
            {
                // Changed back before it started: nothing changes
                group.NextStreakMode = null;
                group.NextStreakModeFrom = null;
            }
            else
            {
                var members = group.Members.Count(x => x.IsActive);
                if (mode == StreakMode.Collective && members > _options.CollectiveMaxMembers)
                {
                    throw new GroupRefusedException(GroupRefusal.TooBigForCollective,
                        $"A group streak is for groups of up to {_options.CollectiveMaxMembers} members");
                }

                group.NextStreakMode = mode;
                group.NextStreakModeFrom = Today(group).AddDays(1);
            }

            // The limit follows the chosen mode at once, so a collective group doesn't fill up before tomorrow
            group.MaxMembers = MaxMembersFor(mode);
        }

        await _groups.SaveChangesAsync();
        return await ToDtoAsync(group, _user.UserId);
    }

    public async Task<GroupDto?> RegenerateInviteAsync(Guid groupId)
    {
        var group = await OwnedGroupAsync(groupId);
        if (group is null) return null;

        // The old link stops working at once
        group.InviteToken = GroupRules.NewInviteToken();
        await _groups.SaveChangesAsync();
        return await ToDtoAsync(group, _user.UserId);
    }

    public async Task<GroupDto?> RemoveMemberAsync(Guid groupId, Guid memberId)
    {
        var group = await OwnedGroupAsync(groupId);
        var member = group?.Members.FirstOrDefault(x => x.Id == memberId && x.IsActive);
        if (group is null || member is null) return null;

        if (member.UserId == group.OwnerUserId) throw new BadRequestException("The owner leaves the group instead");

        var now = Now;
        member.RemovedAt = now;
        member.LeftAt = now;
        await StopFollowingAsync(group, member, now);
        await _groups.SaveChangesAsync();

        _logger.LogInformation("Member removed from group {GroupId}", group.Id);
        return await ToDtoAsync(group, _user.UserId);
    }

    public async Task<GroupDto?> RestoreMemberAsync(Guid groupId, Guid memberId)
    {
        var group = await OwnedGroupAsync(groupId);
        var member = group?.Members.FirstOrDefault(x => x.Id == memberId && x.RemovedAt is not null);
        if (group is null || member is null) return null;

        // Let back, not put back: they come in by the link like anyone else
        member.RemovedAt = null;
        await _groups.SaveChangesAsync();
        return await ToDtoAsync(group, _user.UserId);
    }

    public async Task<bool> LeaveAsync(Guid groupId)
    {
        var userId = _user.UserId;
        var group = await MemberGroupAsync(groupId);
        var member = group?.Members.First(x => x.UserId == userId && x.IsActive);
        if (group is null || member is null) return false;

        var now = Now;
        member.LeftAt = now;

        if (group.OwnerUserId != userId)
        {
            await StopFollowingAsync(group, member, now);
        }
        else if (group.SourceType == SyncSourceType.Material)
        {
            // Nobody else can own someone's private material: the group ends with its owner leaving
            await ArchiveAsync(group, now);
        }
        else if (group.Members.Where(x => x.IsActive).MinBy(x => x.JoinedAt) is { } next)
        {
            group.OwnerUserId = next.UserId;
        }
        else
        {
            await ArchiveAsync(group, now);
        }

        await _groups.SaveChangesAsync();
        return true;
    }

    public async Task<GroupDto?> NudgeAsync(Guid groupId, Guid memberId, NudgePhrase phrase)
    {
        if (!Enum.IsDefined(phrase)) throw new BadRequestException("Unknown phrase");

        var userId = _user.UserId;
        var group = await MemberGroupAsync(groupId);
        if (group is null) return null;

        var views = await _groups.GetMemberViewsAsync(group.Id);
        var me = views.First(x => x.UserId == userId && x.IsActive);
        var target = views.FirstOrDefault(x => x.MemberId == memberId && x.IsActive);
        if (target is null) return null;
        if (target.UserId == userId) throw new BadRequestException("A nudge is for someone else");

        var standing = await _standings.ComputeAsync(group, views);
        if (standing.Members.GetValueOrDefault(target.MemberId)?.StudiedToday == true)
            throw new GroupRefusedException(GroupRefusal.AlreadyStudied, "They already studied today");
        if ((await _groups.GetNudgesOffAsync([target.UserId])).Count > 0)
            throw new GroupRefusedException(GroupRefusal.NudgesOff, "They turned nudges off");
        if (await _groups.CountNudgesSentAsync(userId, standing.Today) >= _options.MaxNudgesPerDay)
            throw new GroupRefusedException(GroupRefusal.TooManyNudges, $"At most {_options.MaxNudgesPerDay} nudges a day");

        var now = Now;
        var nudge = new GroupNudge
        {
            Id = Guid.NewGuid(),
            GroupId = group.Id,
            FromUserId = userId,
            ToUserId = target.UserId,
            LocalDate = standing.Today,
            Phrase = phrase,
            CreatedAt = now,
        };
        if (!await _groups.TryAddNudgeAsync(nudge))
            throw new GroupRefusedException(GroupRefusal.AlreadyNudged, "One nudge a day to the same person");

        // It reaches them like a reminder: in the feed, and in Telegram when they have it
        if (_notifications is not null)
        {
            var telegram = await _groups.HasActiveTelegramAsync(target.UserId);
            await _notifications.TryAddAsync(new UserNotification
            {
                Id = Guid.NewGuid(),
                UserId = target.UserId,
                Type = NotificationType.Nudge,
                PeriodKey = $"{standing.Today:yyyy-MM-dd}:{nudge.Id:N}"[..16],
                Data = System.Text.Json.JsonSerializer.SerializeToDocument(
                    new NudgeData(group.Id, group.Name, me.Nickname ?? "", phrase),
                    NudgeJson),
                CreatedAt = now,
                TelegramQueuedAt = telegram ? now : null,
            });
            if (telegram) _telegramJobs?.DeliverSoon();
        }

        return await ToDtoAsync(group, userId);
    }

    public async Task<bool> DeleteAsync(Guid groupId)
    {
        var group = await OwnedGroupAsync(groupId);
        if (group is null) return false;

        await ArchiveAsync(group, Now);
        await _groups.SaveChangesAsync();
        return true;
    }

    public async Task<GroupInviteDto?> PreviewInviteAsync(string token)
    {
        if (!GroupRules.LooksLikeToken(token)) return null;

        var group = await _groups.GetByTokenAsync(token);
        if (group is null || group.ArchivedAt is not null) return null;

        var members = await _groups.CountActiveMembersAsync(group.Id);
        return new GroupInviteDto
        {
            GroupName = group.Name,
            MaterialTitle = await TitleOfAsync(group),
            MemberCount = members,
            IsFull = members >= group.MaxMembers,
        };
    }

    public async Task<GroupDto?> JoinAsync(string token, string? nickname = null)
    {
        if (!GroupRules.LooksLikeToken(token)) return null;

        var userId = _user.UserId;
        var group = await _groups.GetByTokenAsync(token);
        if (group is null || group.ArchivedAt is not null) return null;

        await RequireNicknameAsync(userId, nickname);

        // What the new member's copy is made from, read before the lock: building it may take a moment
        LibraryItem? item = null;
        PublishedSource? published = null;
        if (group.SourceType == SyncSourceType.Library)
        {
            item = await _library.GetItemAsync(group.SourceId);
            if (item is not { Status: LibraryItemStatus.Published })
                throw new ConflictException("The library material is no longer published");
        }
        else
        {
            published = await _publisher.PublishAsync(group.SourceId);
            if (published is null) return null;
        }

        var now = Now;
        Guid materialId;
        var resumed = false;

        await using (var lockScope = await _locks.AcquireAsync(LimitScope.GroupJoin, group.Id))
        {
            var member = await _groups.GetMemberAsync(group.Id, userId);
            if (member?.RemovedAt is not null)
                throw new GroupRefusedException(GroupRefusal.Removed, "You were removed from this group");

            if (member is { LeftAt: null, MaterialId: { } current })
            {
                // Already in: the link just opens the group
                materialId = current;
            }
            else
            {
                if (member is not { LeftAt: null } && await _groups.CountActiveMembersAsync(group.Id) >= group.MaxMembers)
                    throw new GroupRefusedException(GroupRefusal.Full, "This group is full");

                (materialId, resumed) = item is not null
                    ? (await LibraryCopyAsync(item, userId, now), false)
                    : await GroupCopyAsync(group, published!, userId, now);

                if (member is null)
                {
                    await _groups.AddMemberAsync(new GroupMember
                    {
                        Id = Guid.NewGuid(),
                        GroupId = group.Id,
                        UserId = userId,
                        MaterialId = materialId,
                        JoinedAt = now,
                    });
                }
                else
                {
                    // Back after leaving, or their copy was deleted: days count from now
                    if (member.LeftAt is not null) member.JoinedAt = now;
                    member.LeftAt = null;
                    member.MaterialId = materialId;
                }

                await _groups.SaveChangesAsync();
            }

            await lockScope.CommitAsync();
        }

        // A copy frozen when they left catches up with everything since, keeping its progress
        if (resumed) await _copySync.SyncCopyAsync(materialId, LibrarySnapshotSource.ToContent(published!.Snapshot, published.Version));

        return await GetAsync(group.Id);
    }

    public async Task SyncSourcesAsync(CancellationToken ct = default)
    {
        foreach (var sourceId in await _groups.GetActiveMaterialSourceIdsAsync())
        {
            if (ct.IsCancellationRequested) return;

            var report = await _copySync.SyncSourceAsync(SyncSourceType.Material, sourceId, ct);
            if (!report.IsGone) continue;

            // The owner deleted the material: the groups on it end, the copies keep what they have
            var now = Now;
            foreach (var group in await _groups.GetActiveBySourceAsync(SyncSourceType.Material, sourceId))
                group.ArchivedAt = now;
            await _groups.SaveChangesAsync();
            _logger.LogInformation("Groups on material {MaterialId} ended: the material is gone", sourceId);
        }
    }

    public async Task CloseDaysAsync(CancellationToken ct = default)
    {
        var written = 0;
        foreach (var group in await _groups.GetActiveWithMembersAsync())
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                written += await _standings.CloseDaysAsync(group);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One group's trouble waits for the next run; the others go on
                _logger.LogError(exception, "Days of group {GroupId} were not closed", group.Id);
            }
        }

        if (written > 0) _logger.LogInformation("Group days closed: {Count}", written);

        // A nudge only matters on its day; a month of them is kept for the record
        await _groups.DeleteNudgesBeforeAsync(Now.AddDays(-30));
    }

    // This week's ranking: points, then days, then name; members without a material go last
    private static List<GroupMemberView> Ranked(IEnumerable<GroupMemberView> views, GroupStanding standing)
    {
        var active = views.Where(x => x.IsActive).ToList();
        var order = GroupScoring.Ranking(active.Select(x => (x.MemberId,
            standing.Members.GetValueOrDefault(x.MemberId)?.WeekPoints ?? -1,
            standing.Members.GetValueOrDefault(x.MemberId)?.WeekDays ?? -1,
            x.Nickname ?? "")));
        return order.Select(id => active.First(x => x.MemberId == id)).ToList();
    }

    private static GroupCollectiveDto? Collective(GroupStanding standing) =>
        standing.CollectiveStreak is { } streak
            ? new GroupCollectiveDto { Streak = streak, ExpectedToday = standing.ExpectedToday, ActiveToday = standing.ActiveToday }
            : null;

    // A locked library copy studies the library material; a material of the user's own is its own source.
    // A locked copy of anything else follows someone else's material and can't lead a group
    private static (SyncSourceType Type, Guid SourceId) SourceOf(Material material)
    {
        if (material.LockedAt is null) return (SyncSourceType.Material, material.Id);

        return material is { SyncSourceType: SyncSourceType.Library, SyncSourceId: { } itemId }
            ? (SyncSourceType.Library, itemId)
            : throw new GroupRefusedException(GroupRefusal.NotOwnMaterial,
                "This material follows someone else's; a group can be made from your own material or a library one");
    }

    private async Task<Guid> LibraryCopyAsync(LibraryItem item, Guid userId, DateTime now)
    {
        if (await _library.FindCopyAsync(item.Id, userId, item.SourceMaterialId) is { } existing) return existing;

        await _limits.EnsureMaterialPlaceAsync(userId, libraryCopy: true);
        var copy = LibrarySnapshotMapper.ToMaterial(
            LibrarySnapshotJson.FromDocument(item.Snapshot), item.Id, item.Version, userId, now,
            locked: _copySyncOptions.LockNewCopies, dictionaryLanguage: item.Language);
        item.ImportsCount++;
        await _materials.AddAsync(copy);
        return copy.Id;
    }

    private async Task<(Guid MaterialId, bool Resumed)> GroupCopyAsync(
        StudyGroup group, PublishedSource published, Guid userId, DateTime now)
    {
        // Their copy from before, with its progress: it follows again
        if (await _groups.FindFollowingCopyAsync(userId, SyncSourceType.Material, group.SourceId) is { } existing)
        {
            var resumed = existing.SyncSourceGoneAt is not null;
            existing.SyncSourceGoneAt = null;
            return (existing.Id, resumed);
        }

        await _limits.EnsureMaterialPlaceAsync(userId, libraryCopy: false);
        var copy = LibrarySnapshotMapper.ToMaterial(
            published.Snapshot, group.SourceId, published.Version, userId, now, locked: true, sourceType: SyncSourceType.Material);
        await _materials.AddAsync(copy);
        return (copy.Id, false);
    }

    // The member's copy of the owner's material stops following it, unless another of their groups still uses it
    private async Task StopFollowingAsync(StudyGroup group, GroupMember member, DateTime now)
    {
        if (group.SourceType != SyncSourceType.Material || member.MaterialId is not { } materialId) return;
        // The owner studies the original itself
        if (member.UserId == group.OwnerUserId && materialId == group.SourceId) return;

        if (!await _groups.HasOtherActiveMembershipAsync(member.UserId, SyncSourceType.Material, group.SourceId, group.Id))
            await _groups.FreezeCopyAsync(materialId, now);
    }

    private async Task ArchiveAsync(StudyGroup group, DateTime now)
    {
        group.ArchivedAt = now;
        foreach (var member in group.Members.Where(x => x.IsActive || x.LeftAt == now))
            await StopFollowingAsync(group, member, now);
    }

    private async Task<StudyGroup?> MemberGroupAsync(Guid groupId)
    {
        var group = await _groups.GetAsync(groupId);
        return group is { ArchivedAt: null } && group.Members.Any(x => x.UserId == _user.UserId && x.IsActive) ? group : null;
    }

    // Members who aren't the owner are told no; anyone else learns nothing about the group
    private async Task<StudyGroup?> OwnedGroupAsync(Guid groupId)
    {
        var group = await MemberGroupAsync(groupId);
        if (group is null) return null;

        return group.OwnerUserId == _user.UserId
            ? group
            : throw new ForbiddenException("Only the owner of the group can do this");
    }

    // Members are shown by nickname: a user without one gives it with the form, under the library's rules
    private async Task RequireNicknameAsync(Guid userId, string? given)
    {
        if (!string.IsNullOrWhiteSpace(await _groups.GetNicknameAsync(userId))) return;

        if (string.IsNullOrWhiteSpace(given) || _profiles is null)
            throw new GroupRefusedException(GroupRefusal.NicknameRequired, "Members are shown by nickname: set one first");

        await _profiles.RememberNicknameAsync(userId, LibraryRules.NormalizeNickname(given));
    }

    private int MaxMembersFor(StreakMode mode) =>
        mode == StreakMode.Collective ? Math.Min(_options.CollectiveMaxMembers, _options.MaxMembers) : _options.MaxMembers;

    private DateOnly Today(StudyGroup group) => UserTimeZone.LocalDate(Now, UserTimeZone.Resolve(group.TimeZone));

    // A mode chosen for a day that has come is the mode now
    private bool ApplyPendingMode(StudyGroup group)
    {
        if (group is not { NextStreakMode: { } next, NextStreakModeFrom: { } from } || from > Today(group)) return false;

        group.StreakMode = next;
        group.NextStreakMode = null;
        group.NextStreakModeFrom = null;
        return true;
    }

    private async Task<string> TitleOfAsync(StudyGroup group) => group.SourceType == SyncSourceType.Library
        ? (await _library.GetItemAsync(group.SourceId))?.Title ?? group.Name
        : await _groups.GetMaterialTitleAsync(group.SourceId) ?? group.Name;

    private async Task<GroupDto> ToDtoAsync(StudyGroup group, Guid userId)
    {
        var views = await _groups.GetMemberViewsAsync(group.Id);
        var isOwner = group.OwnerUserId == userId;
        var standing = await _standings.ComputeAsync(group, views);
        var ranked = Ranked(views, standing);
        // A change already started shows as the mode; one still ahead as the next
        var nextAhead = group.NextStreakModeFrom is { } from && from > standing.Today;
        var nudged = await _groups.GetNudgedAsync(userId, standing.Today);
        var nudgesOff = await _groups.GetNudgesOffAsync(ranked.Select(x => x.UserId).ToList());

        return new GroupDto
        {
            Id = group.Id,
            Name = group.Name,
            MaterialTitle = await TitleOfAsync(group),
            IsFromLibrary = group.SourceType == SyncSourceType.Library,
            MyMaterialId = views.FirstOrDefault(x => x.UserId == userId && x.IsActive)?.MaterialId,
            IsOwner = isOwner,
            StreakMode = standing.Mode,
            NextStreakMode = nextAhead ? group.NextStreakMode : null,
            NextStreakModeFrom = nextAhead ? group.NextStreakModeFrom : null,
            TimeZone = group.TimeZone,
            MaxMembers = group.MaxMembers,
            InviteToken = group.InviteToken,
            CreatedAt = group.CreatedAt,
            Today = standing.Today,
            WeekStart = standing.WeekStart,
            Collective = Collective(standing),
            Members = ranked
                .Select((x, index) =>
                {
                    var stats = standing.Members.GetValueOrDefault(x.MemberId);
                    var isYou = x.UserId == userId;
                    return new GroupMemberDto
                    {
                        Id = x.MemberId,
                        Nickname = x.Nickname,
                        IsOwner = x.UserId == group.OwnerUserId,
                        IsYou = isYou,
                        JoinedAt = x.JoinedAt,
                        Rank = index + 1,
                        StudiedToday = stats?.StudiedToday ?? false,
                        Streak = stats?.Streak ?? 0,
                        WeekDays = stats?.WeekDays ?? 0,
                        WeekPoints = stats?.WeekPoints ?? 0,
                        Progress = stats?.Progress,
                        // Nobody sees how often someone else was wrong
                        Accuracy = isYou && stats is { WeekFirstAttempts: > 0 }
                            ? Math.Round(100.0 * stats.WeekFirstCorrect / stats.WeekFirstAttempts, 1)
                            : null,
                        CanNudge = !isYou && stats is { StudiedToday: false }
                                          && !nudged.Contains(x.UserId) && !nudgesOff.Contains(x.UserId),
                    };
                })
                .ToList(),
            Removed = isOwner
                ? views.Where(x => x.RemovedAt is not null)
                    .OrderByDescending(x => x.RemovedAt)
                    .Select(x => new GroupRemovedMemberDto { Id = x.MemberId, Nickname = x.Nickname, RemovedAt = x.RemovedAt!.Value })
                    .ToList()
                : [],
        };
    }
}

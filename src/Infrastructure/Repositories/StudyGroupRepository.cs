using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Material;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class StudyGroupRepository : IStudyGroupRepository
{
    private readonly AppDbContext _db;

    public StudyGroupRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<StudyGroup?> GetAsync(Guid groupId) =>
        _db.StudyGroups.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == groupId);

    public Task<StudyGroup?> GetByTokenAsync(string inviteToken) =>
        _db.StudyGroups.FirstOrDefaultAsync(x => x.InviteToken == inviteToken);

    public Task<GroupMember?> GetMemberAsync(Guid groupId, Guid userId) =>
        _db.GroupMembers.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == userId);

    public Task<int> CountActiveMembersAsync(Guid groupId) =>
        _db.GroupMembers.CountAsync(x => x.GroupId == groupId && x.LeftAt == null && x.RemovedAt == null);

    public async Task AddMemberAsync(GroupMember member) => await _db.GroupMembers.AddAsync(member);

    public Task<List<StudyGroup>> ListForUserAsync(Guid userId) =>
        _db.StudyGroups
            .Include(x => x.Members)
            .Where(x => x.ArchivedAt == null
                        && x.Members.Any(m => m.UserId == userId && m.LeftAt == null && m.RemovedAt == null))
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();

    public Task<int> CountOwnedActiveAsync(Guid userId) =>
        _db.StudyGroups.CountAsync(x => x.OwnerUserId == userId && x.ArchivedAt == null);

    public async Task AddAsync(StudyGroup group) => await _db.StudyGroups.AddAsync(group);

    public Task<List<GroupMemberView>> GetMemberViewsAsync(Guid groupId) =>
        (from member in _db.GroupMembers.AsNoTracking()
         where member.GroupId == groupId
         join profile in _db.UserProfiles.AsNoTracking() on member.UserId equals profile.UserId into profiles
         from profile in profiles.DefaultIfEmpty()
         select new GroupMemberView(member.Id, member.UserId, profile == null ? null : profile.Nickname, member.MaterialId,
             member.JoinedAt, member.LeftAt, member.RemovedAt))
        .ToListAsync();

    public Task<string?> GetNicknameAsync(Guid userId) =>
        _db.UserProfiles.AsNoTracking().Where(x => x.UserId == userId).Select(x => x.Nickname).FirstOrDefaultAsync();

    public Task<bool> HasOtherActiveMembershipAsync(Guid userId, SyncSourceType type, Guid sourceId, Guid exceptGroupId) =>
        _db.GroupMembers.AnyAsync(x => x.UserId == userId && x.GroupId != exceptGroupId
                                       && x.LeftAt == null && x.RemovedAt == null
                                       && x.Group.ArchivedAt == null && x.Group.SourceType == type && x.Group.SourceId == sourceId);

    public async Task<bool> FreezeCopyAsync(Guid materialId, DateTime now) =>
        await _db.Materials
            .Where(x => x.Id == materialId && x.SyncSourceType == SyncSourceType.Material
                        && x.LockedAt != null && x.SyncSourceGoneAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SyncSourceGoneAt, now)) == 1;

    public Task<Material?> GetMaterialForSnapshotAsync(Guid materialId) =>
        _db.Materials
            .AsNoTracking()
            .Include(m => m.Notes)
            .Include(m => m.Essays)
                .ThenInclude(e => e.Drafts)
            .Include(m => m.Questions)
                .ThenInclude(q => q.Options)
            .Include(m => m.Dictionaries)
                .ThenInclude(d => d.Entries)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.Id == materialId);

    public Task<Material?> GetOwnMaterialAsync(Guid materialId, Guid userId) =>
        _db.Materials.AsNoTracking().FirstOrDefaultAsync(x => x.Id == materialId && x.UserId == userId);

    public Task<Material?> FindFollowingCopyAsync(Guid userId, SyncSourceType type, Guid sourceId) =>
        _db.Materials
            .Where(x => x.UserId == userId && x.SyncSourceType == type && x.SyncSourceId == sourceId && x.LockedAt != null)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync();

    public Task<string?> GetMaterialTitleAsync(Guid materialId) =>
        _db.Materials.AsNoTracking().Where(x => x.Id == materialId).Select(x => x.Title).FirstOrDefaultAsync();

    public Task<MaterialSourceSnapshot?> GetSourceSnapshotAsync(Guid materialId) =>
        _db.MaterialSourceSnapshots.FirstOrDefaultAsync(x => x.MaterialId == materialId);

    public async Task AddSourceSnapshotAsync(MaterialSourceSnapshot snapshot) => await _db.MaterialSourceSnapshots.AddAsync(snapshot);

    public Task<List<Guid>> GetActiveMaterialSourceIdsAsync() =>
        _db.StudyGroups
            .Where(x => x.ArchivedAt == null && x.SourceType == SyncSourceType.Material)
            .Select(x => x.SourceId)
            .Distinct()
            .ToListAsync();

    public Task<List<StudyGroup>> GetActiveBySourceAsync(SyncSourceType type, Guid sourceId) =>
        _db.StudyGroups.Where(x => x.ArchivedAt == null && x.SourceType == type && x.SourceId == sourceId).ToListAsync();

    public async Task<List<Application.MaterialHistory.ActivityPoint>> GetStudyEventsAsync(
        IReadOnlyCollection<Guid> materialIds, DateTime fromUtc)
    {
        var types = Domain.Utility.Activity.StudyActivity.Types;
        var events = await _db.MaterialActivityEvents
            .AsNoTracking()
            .Where(x => materialIds.Contains(x.MaterialId) && x.OccurredAt >= fromUtc && types.Contains(x.Type))
            .ToListAsync();

        return events.Select(Application.MaterialHistory.MaterialActivities.ToPoint).ToList();
    }

    public async Task<List<(Guid MaterialId, DateOnly Date)>> GetStudyDaysAsync(
        IReadOnlyCollection<Guid> userIds, IReadOnlyCollection<Guid> materialIds, DateOnly from)
    {
        var rows = await _db.MaterialDailyStats
            .AsNoTracking()
            .Where(x => userIds.Contains(x.UserId) && materialIds.Contains(x.MaterialId) && x.LocalDate >= from
                        && x.QuestionsAnswered + x.CardsReviewed + x.EssaysChecked > 0)
            .Select(x => new { x.MaterialId, x.LocalDate })
            .ToListAsync();

        return rows.Select(x => (x.MaterialId, x.LocalDate)).ToList();
    }

    public async Task<Dictionary<Guid, double>> GetLatestMasteryAsync(
        IReadOnlyCollection<Guid> userIds, IReadOnlyCollection<Guid> materialIds)
    {
        var rows = await _db.MaterialDailyStats
            .AsNoTracking()
            .Where(x => userIds.Contains(x.UserId) && materialIds.Contains(x.MaterialId))
            .GroupBy(x => x.MaterialId)
            .Select(x => new
            {
                MaterialId = x.Key,
                Mastery = x.OrderByDescending(d => d.LocalDate).Select(d => d.MasteryPercent).First(),
            })
            .ToListAsync();

        return rows.ToDictionary(x => x.MaterialId, x => x.Mastery);
    }

    public Task<Dictionary<Guid, string?>> GetTimeZonesAsync(IReadOnlyCollection<Guid> userIds) =>
        _db.UserProfiles.AsNoTracking()
            .Where(x => userIds.Contains(x.UserId))
            .ToDictionaryAsync(x => x.UserId, x => x.TimeZone);

    public Task<List<GroupDay>> GetGroupDaysAsync(Guid groupId, DateOnly from) =>
        _db.GroupDays.AsNoTracking().Where(x => x.GroupId == groupId && x.LocalDate >= from).ToListAsync();

    public Task<DateOnly?> GetLastGroupDayAsync(Guid groupId) =>
        _db.GroupDays.Where(x => x.GroupId == groupId).MaxAsync(x => (DateOnly?)x.LocalDate);

    // A plain insert: a second run, even on another server, finds the day there and changes nothing
    public async Task<bool> TryAddGroupDayAsync(GroupDay day) =>
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO "GroupDays" ("GroupId", "LocalDate", "Mode", "Expected", "Active", "Kept", "ComputedAt")
             VALUES ({day.GroupId}, {day.LocalDate}, {(int)day.Mode}, {day.Expected}, {day.Active}, {day.Kept}, {day.ComputedAt})
             ON CONFLICT DO NOTHING
             """) == 1;

    public async Task<HashSet<Guid>> GetNudgedAsync(Guid fromUserId, DateOnly date) =>
        (await _db.GroupNudges.Where(x => x.FromUserId == fromUserId && x.LocalDate == date).Select(x => x.ToUserId).ToListAsync())
        .ToHashSet();

    public Task<int> CountNudgesSentAsync(Guid fromUserId, DateOnly date) =>
        _db.GroupNudges.CountAsync(x => x.FromUserId == fromUserId && x.LocalDate == date);

    public async Task<HashSet<Guid>> GetNudgesOffAsync(IReadOnlyCollection<Guid> userIds) =>
        (await _db.UserNotificationSettings.AsNoTracking()
            .Where(x => userIds.Contains(x.UserId) && !x.AllowNudges)
            .Select(x => x.UserId)
            .ToListAsync())
        .ToHashSet();

    // The unique pair-and-day index turns a second nudge, even from a parallel request, into a no-op
    public async Task<bool> TryAddNudgeAsync(GroupNudge nudge) =>
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO "GroupNudges" ("Id", "GroupId", "FromUserId", "ToUserId", "LocalDate", "Phrase", "CreatedAt")
             VALUES ({nudge.Id}, {nudge.GroupId}, {nudge.FromUserId}, {nudge.ToUserId}, {nudge.LocalDate}, {(int)nudge.Phrase}, {nudge.CreatedAt})
             ON CONFLICT DO NOTHING
             """) == 1;

    public Task<bool> HasActiveTelegramAsync(Guid userId) =>
        _db.TelegramLinks.AnyAsync(x => x.UserId == userId && x.BlockedAt == null);

    public Task<int> DeleteNudgesBeforeAsync(DateTime before) =>
        _db.GroupNudges.Where(x => x.CreatedAt < before).ExecuteDeleteAsync();

    public Task<List<StudyGroup>> GetActiveWithMembersAsync() =>
        _db.StudyGroups.Include(x => x.Members).Where(x => x.ArchivedAt == null).ToListAsync();

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}

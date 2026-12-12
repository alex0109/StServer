using Application.DTOs.Library;
using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Library;
using Domain.Utility.Material;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class LibraryRepository : ILibraryRepository
{
    private readonly AppDbContext _db;

    public LibraryRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<Material?> GetMaterialForSnapshotAsync(Guid materialId, Guid userId) =>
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
            .FirstOrDefaultAsync(m => m.Id == materialId && m.UserId == userId);

    // The list never loads snapshots: only the columns cards show
    public async Task<(List<LibraryItemSummaryDto> Items, int Total)> ListPublishedAsync(
        Guid? userId, string? search, MaterialType? type, int skip, int take, string? language = null)
    {
        var query = _db.LibraryItems.Where(x => x.Status == LibraryItemStatus.Published);

        if (language is not null)
            query = query.Where(x => x.Language == language);

        query = Search(query, search);

        if (type is not null)
            query = query.Where(x => x.Type == type);

        var total = await query.CountAsync();

        var items = await Summaries(query.OrderByDescending(x => x.PublishedAt).ThenBy(x => x.Id).Skip(skip).Take(take), userId)
            .ToListAsync();

        return (items, total);
    }

    // The owner's list: published or archived, the archive newest first
    public async Task<(List<LibraryItemSummaryDto> Items, int Total)> ListForAdminAsync(
        Guid userId, LibraryItemStatus status, string? search, int skip, int take)
    {
        var query = Search(_db.LibraryItems.Where(x => x.Status == status), search);
        var total = await query.CountAsync();

        var ordered = status == LibraryItemStatus.Archived
            ? query.OrderByDescending(x => x.ArchivedAt).ThenByDescending(x => x.PublishedAt)
            : query.OrderByDescending(x => x.PublishedAt);

        var items = await Summaries(ordered.ThenBy(x => x.Id).Skip(skip).Take(take), userId).ToListAsync();

        return (items, total);
    }

    private static IQueryable<LibraryItem> Search(IQueryable<LibraryItem> query, string? search)
    {
        if (search is null) return query;

        var pattern = $"%{EscapeLike(search)}%";
        return query.Where(x =>
            EF.Functions.ILike(x.Title, pattern, "\\") || EF.Functions.ILike(x.AuthorNickname, pattern, "\\"));
    }

    private IQueryable<LibraryItemSummaryDto> Summaries(IQueryable<LibraryItem> query, Guid? userId) =>
        query.Select(x => new LibraryItemSummaryDto
        {
            Id = x.Id,
            Title = x.Title,
            Type = x.Type,
            AuthorNickname = x.AuthorNickname,
            NotesCount = x.NotesCount,
            QuestionsCount = x.QuestionsCount,
            DictionariesCount = x.DictionariesCount,
            WordsCount = x.WordsCount,
            ImportsCount = x.ImportsCount,
            Language = x.Language,
            Level = x.Level,
            ExamFormat = x.ExamFormat,
            PublishedAt = x.PublishedAt,
            UpdatedAt = x.UpdatedAt,
            IsMine = x.AuthorUserId == userId,
            IsImported = _db.Materials.Any(m => m.UserId == userId && m.ImportedFromLibraryItemId == x.Id),
            // As FindCopyAsync: a copy, or the author's original
            HasMaterial = _db.Materials.Any(m => m.UserId == userId
                                                 && (m.ImportedFromLibraryItemId == x.Id || m.Id == x.SourceMaterialId)),
            ArchivedAt = x.ArchivedAt,
        });

    public Task<LibraryItem?> GetItemAsync(Guid itemId) =>
        _db.LibraryItems.FirstOrDefaultAsync(x => x.Id == itemId);

    public Task<List<Guid>> GetPublishedItemIdsAsync() =>
        _db.LibraryItems
            .Where(x => x.Status == LibraryItemStatus.Published)
            .OrderBy(x => x.PublishedAt)
            .Select(x => x.Id)
            .ToListAsync();

    public async Task<List<LibraryCopyStatsDto>> GetCopyStatsAsync()
    {
        var versions = await _db.LibraryItems.ToDictionaryAsync(x => x.Id, x => x.Version);

        // Small rows, counted here: the admin panel asks rarely
        var copies = await _db.Materials
            .Where(m => m.ImportedFromLibraryItemId != null)
            .Select(m => new
            {
                ItemId = m.ImportedFromLibraryItemId!.Value,
                IsLocked = m.LockedAt != null && m.SyncSourceGoneAt == null,
                IsUnlocked = m.UnlockedAt != null,
                m.SyncedVersion,
                m.SyncedAt,
            })
            .ToListAsync();

        return copies
            .GroupBy(x => x.ItemId)
            .Select(g =>
            {
                var version = versions.GetValueOrDefault(g.Key);
                var locked = g.Where(x => x.IsLocked).ToList();
                var unlocked = g.Count(x => x.IsUnlocked);
                return new LibraryCopyStatsDto
                {
                    ItemId = g.Key,
                    Version = version,
                    Locked = locked.Count,
                    Lagging = locked.Count(x => x.SyncedVersion is null || x.SyncedVersion < version),
                    Unlocked = unlocked,
                    Free = g.Count() - locked.Count - unlocked,
                    LastSyncedAt = locked.Max(x => x.SyncedAt),
                };
            })
            .ToList();
    }

    // A published one first: an archived twin of the same title is older
    public Task<LibraryItem?> GetOwnItemAsync(Guid authorUserId, string title) =>
        _db.LibraryItems
            .Where(x => x.AuthorUserId == authorUserId && x.Title == title
                        && (x.Status == LibraryItemStatus.Published || x.Status == LibraryItemStatus.Archived))
            .OrderBy(x => x.Status == LibraryItemStatus.Published ? 0 : 1)
            .ThenByDescending(x => x.ArchivedAt)
            .FirstOrDefaultAsync();

    public Task<bool> HasImportedAsync(Guid itemId, Guid userId) =>
        _db.Materials.AnyAsync(m => m.UserId == userId && m.ImportedFromLibraryItemId == itemId);

    public Task<Guid?> FindCopyAsync(Guid itemId, Guid userId, Guid? sourceMaterialId) =>
        _db.Materials
            .Where(m => m.UserId == userId && (m.Id == sourceMaterialId || m.ImportedFromLibraryItemId == itemId))
            .OrderBy(m => m.Id == sourceMaterialId ? 0 : 1)
            .ThenByDescending(m => m.CreatedAt)
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync();

    public async Task AddItemAsync(LibraryItem item)
    {
        await _db.LibraryItems.AddAsync(item);
    }

    public async Task AddRequestAsync(LibraryRequest request)
    {
        await _db.LibraryRequests.AddAsync(request);
    }

    public Task<LibraryRequest?> GetRequestAsync(Guid requestId) =>
        _db.LibraryRequests.FirstOrDefaultAsync(x => x.Id == requestId);

    public Task<List<LibraryRequestDto>> GetUserRequestsAsync(Guid userId, int take) =>
        _db.LibraryRequests
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(take)
            .Select(x => new LibraryRequestDto
            {
                Id = x.Id,
                Type = x.Type,
                Status = x.Status,
                MaterialId = x.MaterialId,
                LibraryItemId = x.LibraryItemId,
                Title = x.Title,
                MaterialType = x.MaterialType,
                AuthorNickname = x.AuthorNickname,
                Comment = x.Comment,
                RejectionReason = x.RejectionReason,
                ReviewComment = x.ReviewComment,
                Language = x.ProposedLanguage,
                Level = x.ProposedLevel,
                ExamFormat = x.ProposedExamFormat,
                CreatedAt = x.CreatedAt,
                ReviewedAt = x.ReviewedAt,
            })
            .ToListAsync();

    // Oldest first: the queue is reviewed in order. Snapshots are loaded per request, not here
    public Task<List<LibraryRequestDetailsDto>> GetRequestsAsync(LibraryRequestStatus? status, int take) =>
        _db.LibraryRequests
            .Where(x => status == null || x.Status == status)
            .OrderBy(x => x.CreatedAt)
            .Take(take)
            .Select(x => new LibraryRequestDetailsDto
            {
                Id = x.Id,
                UserId = x.UserId,
                Type = x.Type,
                Status = x.Status,
                MaterialId = x.MaterialId,
                LibraryItemId = x.LibraryItemId,
                Title = x.Title,
                MaterialType = x.MaterialType,
                AuthorNickname = x.AuthorNickname,
                Comment = x.Comment,
                RejectionReason = x.RejectionReason,
                ReviewComment = x.ReviewComment,
                Language = x.ProposedLanguage,
                Level = x.ProposedLevel,
                ExamFormat = x.ProposedExamFormat,
                CreatedAt = x.CreatedAt,
                ReviewedAt = x.ReviewedAt,
            })
            .ToListAsync();

    public Task<int> CountPendingAsync(Guid userId) =>
        _db.LibraryRequests.CountAsync(x => x.UserId == userId && x.Status == LibraryRequestStatus.Pending);

    public Task<bool> HasPendingForMaterialAsync(Guid materialId) =>
        _db.LibraryRequests.AnyAsync(x => x.MaterialId == materialId
                                          && x.Status == LibraryRequestStatus.Pending
                                          && x.Type != LibraryRequestType.Remove);

    public Task<LibraryRequestType?> GetPendingTypeForItemAsync(Guid itemId) =>
        _db.LibraryRequests
            .Where(x => x.LibraryItemId == itemId && x.Status == LibraryRequestStatus.Pending)
            .Select(x => (LibraryRequestType?)x.Type)
            .FirstOrDefaultAsync();

    public Task SaveChangesAsync() => _db.SaveChangesAsync();

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}

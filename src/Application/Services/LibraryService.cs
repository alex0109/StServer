using Application.Sync;
using Application.Constants;
using Application.DTOs.Library;
using Application.DTOs.Material;
using Application.Exceptions;
using Application.Interfaces;
using Application.Library;
using Application.Mappers;
using Domain.Entities;
using Domain.Utility.Library;
using Domain.Utility.Material;
using Domain.Utility.Subscription;
using Application.Observability;

namespace Application.Services;

public class LibraryService : ILibraryService
{
    private const int MaxPageSize = 48;
    private const int RequestsShown = 50;

    private readonly ILibraryRepository _library;
    private readonly IMaterialRepository _materials;
    private readonly IUserContext _user;
    private readonly ILimitLock _limitLock;
    private readonly TimeProvider _time;
    private readonly IContentLimits _limits;
    private readonly IUserProfileService? _profiles;
    private readonly CopySyncOptions _copySync;
    private readonly ISubscriptionTierProvider? _tiers;

    public LibraryService(
        ILibraryRepository library,
        IMaterialRepository materials,
        IUserContext user,
        ILimitLock limitLock,
        TimeProvider time,
        IContentLimits? limits = null,
        IUserProfileService? profiles = null,
        CopySyncOptions? copySync = null,
        ISubscriptionTierProvider? tiers = null)
    {
        _copySync = copySync ?? new CopySyncOptions();
        _tiers = tiers;
        _library = library;
        _materials = materials;
        _user = user;
        _limitLock = limitLock;
        _time = time;
        _limits = limits ?? ContentLimits.Free(materials);
        _profiles = profiles;
    }

    public async Task<LibraryPageDto> ListAsync(string? search, MaterialType? type, int page, int pageSize, string? language = null)
    {
        language = string.IsNullOrWhiteSpace(language) ? null : language.Trim();
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim()[..Math.Min(search.Trim().Length, 100)];

        var (items, total) = await _library.ListPublishedAsync(
            _user.CurrentUserId, search, type, (page - 1) * pageSize, pageSize, language);

        return new LibraryPageDto { Items = items, Total = total, Page = page, PageSize = pageSize };
    }

    public async Task<LibraryItemDto?> GetAsync(Guid itemId)
    {
        var item = await _library.GetItemAsync(itemId);
        if (item is null || item.Status != LibraryItemStatus.Published) return null;

        var userId = _user.CurrentUserId;
        var isImported = userId is { } id && await _library.HasImportedAsync(item.Id, id);
        // The same material "Start learning" would open
        var hasMaterial = userId is { } viewer && await _library.FindCopyAsync(item.Id, viewer, item.SourceMaterialId) is not null;
        var summary = LibraryRules.ToSummaryDto(item, userId, isImported, hasMaterial);

        return new LibraryItemDto
        {
            Id = summary.Id,
            Title = summary.Title,
            Type = summary.Type,
            AuthorNickname = summary.AuthorNickname,
            NotesCount = summary.NotesCount,
            QuestionsCount = summary.QuestionsCount,
            DictionariesCount = summary.DictionariesCount,
            WordsCount = summary.WordsCount,
            ImportsCount = summary.ImportsCount,
            Language = summary.Language,
            Level = summary.Level,
            ExamFormat = summary.ExamFormat,
            PublishedAt = summary.PublishedAt,
            UpdatedAt = summary.UpdatedAt,
            IsMine = summary.IsMine,
            IsImported = summary.IsImported,
            HasMaterial = summary.HasMaterial,
            Content = LibrarySnapshotJson.FromDocument(item.Snapshot),
            // Only the author sees that their request is waiting
            PendingRequest = summary.IsMine ? await _library.GetPendingTypeForItemAsync(item.Id) : null,
        };
    }

    public async Task<MaterialResponseDto?> ImportAsync(Guid itemId)
    {
        var userId = _user.UserId;

        var item = await _library.GetItemAsync(itemId);
        if (item is null || item.Status != LibraryItemStatus.Published) return null;

        // Same lock as creating a material; library copies have their own limit unless configured otherwise
        await using var limitLock = await _limitLock.AcquireAsync(LimitScope.Materials, userId);

        await _limits.EnsureMaterialPlaceAsync(userId, libraryCopy: true);

        var copy = LibrarySnapshotMapper.ToMaterial(
            LibrarySnapshotJson.FromDocument(item.Snapshot), item.Id, item.Version, userId, _time.GetUtcNow().UtcDateTime,
            locked: _copySync.LockNewCopies, dictionaryLanguage: item.Language);
        item.ImportsCount++;

        await _materials.AddAsync(copy);
        await _materials.SaveChangesAsync();
        await limitLock.CommitAsync();
        AppMetrics.MaterialCreated("library");

        return MaterialMapper.ToDto(copy);
    }

    public async Task<LibraryStartDto?> StartAsync(Guid itemId)
    {
        var item = await _library.GetItemAsync(itemId);
        if (item is null || item.Status != LibraryItemStatus.Published) return null;

        // A second click opens what is already there instead of making a duplicate
        var existing = await _library.FindCopyAsync(item.Id, _user.UserId, item.SourceMaterialId);
        if (existing is { } materialId) return new LibraryStartDto { MaterialId = materialId, IsNew = false };

        var copy = await ImportAsync(itemId);
        return copy is null ? null : new LibraryStartDto { MaterialId = copy.Id, IsNew = true };
    }

    public Task<List<LibraryRequestDto>> GetMyRequestsAsync() =>
        _library.GetUserRequestsAsync(_user.UserId, RequestsShown);

    public async Task<LibraryRequestDto> CreateRequestAsync(LibraryRequestCreateDto dto)
    {
        var userId = _user.UserId;
        var comment = LibraryRules.NormalizeComment(dto.Comment);

        // Sending a material, or a new version of it, is part of the paid plans; taking one's own material out never is
        if (dto.Type != LibraryRequestType.Remove && _tiers is not null && await _tiers.GetTierAsync(userId) == SubscriptionTier.Free)
            throw new PlanRequiredException("Sending materials to the library is part of Plus");

        // One author at a time: counting and adding can't interleave
        await using var limitLock = await _limitLock.AcquireAsync(LimitScope.LibraryRequests, userId);

        if (await _library.CountPendingAsync(userId) >= LibraryRules.MaxPendingRequests)
            throw new LimitExceededException($"At most {LibraryRules.MaxPendingRequests} library requests can wait for review");

        var request = dto.Type switch
        {
            LibraryRequestType.Publish => await PublishRequestAsync(dto, userId),
            LibraryRequestType.Update => await UpdateRequestAsync(dto, userId),
            LibraryRequestType.Remove => await RemoveRequestAsync(dto, userId),
            _ => throw new BadRequestException("Unknown request type"),
        };

        request.Comment = comment;
        // A removal needs no labels; the others may carry the author's suggestion
        if (request.Type != LibraryRequestType.Remove)
        {
            var labels = LibraryLabels.Check(dto.Language, dto.Level, dto.ExamFormat, languageRequired: false);
            request.ProposedLanguage = labels.Language;
            request.ProposedLevel = labels.Level;
            request.ProposedExamFormat = labels.ExamFormat;
        }

        await _library.AddRequestAsync(request);
        await _library.SaveChangesAsync();
        await limitLock.CommitAsync();

        // Next time the form is filled in from the profile
        if (_profiles is not null && request.Type != LibraryRequestType.Remove)
        {
            await _profiles.RememberNicknameAsync(userId, request.AuthorNickname);
        }

        return LibraryRules.ToDto(request);
    }

    public async Task<bool> CancelRequestAsync(Guid requestId)
    {
        var request = await _library.GetRequestAsync(requestId);
        if (request is null || request.UserId != _user.UserId || request.Status != LibraryRequestStatus.Pending)
            return false;

        request.Status = LibraryRequestStatus.Cancelled;
        request.ReviewedAt = _time.GetUtcNow().UtcDateTime;
        await _library.SaveChangesAsync();

        return true;
    }

    private async Task<LibraryRequest> PublishRequestAsync(LibraryRequestCreateDto dto, Guid userId)
    {
        var nickname = LibraryRules.NormalizeNickname(dto.AuthorNickname);
        var (material, snapshot, document) = await SnapshotAsync(dto.MaterialId, userId);

        return NewRequest(userId, LibraryRequestType.Publish, nickname, snapshot.Title, snapshot.Type, material.Id, null, document);
    }

    private async Task<LibraryRequest> UpdateRequestAsync(LibraryRequestCreateDto dto, Guid userId)
    {
        var nickname = LibraryRules.NormalizeNickname(dto.AuthorNickname);
        var item = await GetOwnPublishedItemAsync(dto.LibraryItemId, userId);
        var (material, snapshot, document) = await SnapshotAsync(dto.MaterialId, userId);

        return NewRequest(userId, LibraryRequestType.Update, nickname, snapshot.Title, snapshot.Type, material.Id, item.Id, document);
    }

    private async Task<LibraryRequest> RemoveRequestAsync(LibraryRequestCreateDto dto, Guid userId)
    {
        var item = await GetOwnPublishedItemAsync(dto.LibraryItemId, userId);

        return NewRequest(userId, LibraryRequestType.Remove, item.AuthorNickname, item.Title, item.Type, item.SourceMaterialId, item.Id, null);
    }

    private async Task<(Material Material, LibrarySnapshot Snapshot, System.Text.Json.JsonDocument Document)> SnapshotAsync(
        Guid? materialId, Guid userId)
    {
        if (materialId is not Guid id) throw new BadRequestException("Choose a material");

        var material = await _library.GetMaterialForSnapshotAsync(id, userId)
                       ?? throw new KeyNotFoundException("Material not found");

        // A library copy goes back only through its own library material
        if (material.ImportedFromLibraryItemId is not null)
            throw new BadRequestException("Materials imported from the library can't be sent to it");

        // A group copy is someone else's material while it follows it
        if (material is { SyncSourceType: SyncSourceType.Material, LockedAt: not null })
            throw new BadRequestException("A copy from a study group can't be sent to the library");

        if (await _library.HasPendingForMaterialAsync(material.Id))
            throw new ConflictException("This material already waits for review");

        var snapshot = LibrarySnapshotMapper.FromMaterial(material);

        return (material, snapshot, LibraryRules.ToCheckedDocument(snapshot));
    }

    private async Task<LibraryItem> GetOwnPublishedItemAsync(Guid? itemId, Guid userId)
    {
        if (itemId is not Guid id) throw new BadRequestException("Choose a library material");

        var item = await _library.GetItemAsync(id);
        if (item is null || item.Status != LibraryItemStatus.Published || item.AuthorUserId != userId)
            throw new KeyNotFoundException("Library material not found");

        if (await _library.GetPendingTypeForItemAsync(item.Id) is not null)
            throw new ConflictException("A request about this library material already waits for review");

        return item;
    }

    private LibraryRequest NewRequest(
        Guid userId,
        LibraryRequestType type,
        string nickname,
        string title,
        MaterialType materialType,
        Guid? materialId,
        Guid? itemId,
        System.Text.Json.JsonDocument? snapshot) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = type,
        Status = LibraryRequestStatus.Pending,
        MaterialId = materialId,
        LibraryItemId = itemId,
        Title = title,
        MaterialType = materialType,
        AuthorNickname = nickname,
        Snapshot = snapshot,
        CreatedAt = _time.GetUtcNow().UtcDateTime,
    };
}

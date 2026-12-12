using Domain.Utility.Material;
using Application.DTOs.Library;
using Application.Exceptions;
using Application.Interfaces;
using Application.Library;
using Domain.Entities;
using Domain.Utility.Library;

namespace Application.Services;

// The library owner's side. Content is never edited here either: an approval only moves the
// snapshot the author sent into the library
public class LibraryAdminService : ILibraryAdminService
{
    private const int RequestsShown = 200;
    private const int MaxPageSize = 100;

    private readonly ILibraryRepository _library;
    private readonly IUserContext _user;
    private readonly TimeProvider _time;
    private readonly ICopySyncJobs? _copySync;

    public LibraryAdminService(ILibraryRepository library, IUserContext user, TimeProvider time, ICopySyncJobs? copySync = null)
    {
        _copySync = copySync;
        _library = library;
        _user = user;
        _time = time;
    }

    public Task<List<LibraryRequestDetailsDto>> GetRequestsAsync(LibraryRequestStatus? status) =>
        _library.GetRequestsAsync(status, RequestsShown);

    public async Task<LibraryPageDto> ListItemsAsync(bool archived, string? search, int page, int pageSize)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim()[..Math.Min(search.Trim().Length, 100)];

        var status = archived ? LibraryItemStatus.Archived : LibraryItemStatus.Published;
        var (items, total) = await _library.ListForAdminAsync(_user.UserId, status, search, (page - 1) * pageSize, pageSize);

        return new LibraryPageDto { Items = items, Total = total, Page = page, PageSize = pageSize };
    }

    public async Task<LibraryRequestDetailsDto?> GetRequestAsync(Guid requestId)
    {
        var request = await _library.GetRequestAsync(requestId);
        if (request is null) return null;

        var dto = LibraryRules.ToDto(request);

        return new LibraryRequestDetailsDto
        {
            Id = dto.Id,
            Type = dto.Type,
            Status = dto.Status,
            MaterialId = dto.MaterialId,
            LibraryItemId = dto.LibraryItemId,
            Title = dto.Title,
            MaterialType = dto.MaterialType,
            AuthorNickname = dto.AuthorNickname,
            Comment = dto.Comment,
            RejectionReason = dto.RejectionReason,
            ReviewComment = dto.ReviewComment,
            Language = dto.Language,
            Level = dto.Level,
            ExamFormat = dto.ExamFormat,
            CreatedAt = dto.CreatedAt,
            ReviewedAt = dto.ReviewedAt,
            UserId = request.UserId,
            Content = request.Snapshot is null ? null : LibrarySnapshotJson.FromDocument(request.Snapshot),
        };
    }

    public async Task<LibraryRequestDto?> ApproveAsync(Guid requestId, LibraryLabelsDto? labels = null)
    {
        var request = await GetPendingAsync(requestId);
        if (request is null) return null;

        var now = _time.GetUtcNow().UtcDateTime;
        var current = request.Type == LibraryRequestType.Update ? await GetPublishedAsync(request.LibraryItemId) : null;
        // A published material always has its language; a removal needs none
        var checkedLabels = request.Type == LibraryRequestType.Remove
            ? LibraryLabels.None
            : labels is not null
                ? LibraryLabels.Check(labels.Language, labels.Level, labels.ExamFormat, languageRequired: true)
                : LibraryLabels.Check(
                    request.ProposedLanguage ?? current?.Language,
                    request.ProposedLevel ?? current?.Level,
                    request.ProposedExamFormat ?? current?.ExamFormat,
                    languageRequired: true);

        switch (request.Type)
        {
            case LibraryRequestType.Publish:
            {
                // Requests sent before keys existed get them here
                var snapshot = LibrarySnapshotJson.FromDocument(request.Snapshot!);
                LibrarySnapshotKeys.Complete(snapshot, current: null);

                var item = NewItem(
                    LibrarySnapshotJson.ToDocument(snapshot), request.AuthorNickname, request.UserId, request.MaterialId, now);
                LibraryRules.SetLabels(item, checkedLabels);
                await _library.AddItemAsync(item);
                request.LibraryItemId = item.Id;
                break;
            }
            case LibraryRequestType.Update:
            {
                var item = await GetPublishedAsync(request.LibraryItemId);
                var snapshot = LibrarySnapshotJson.FromDocument(request.Snapshot!);

                // The author's rows keep their keys by themselves; a row made again, or a request sent before keys,
                // takes the key of the same content in the current version. An unclear match gets a new key
                LibrarySnapshotKeys.Complete(snapshot, LibrarySnapshotJson.FromDocument(item.Snapshot));

                // A copy of the request's snapshot: the request keeps its own for history
                LibraryRules.Apply(item, snapshot, LibrarySnapshotJson.ToDocument(snapshot));
                item.AuthorNickname = request.AuthorNickname;
                item.SourceMaterialId = request.MaterialId;
                LibraryRules.SetLabels(item, checkedLabels);
                item.UpdatedAt = now;
                item.Version++;
                break;
            }
            case LibraryRequestType.Remove:
            {
                var item = await GetPublishedAsync(request.LibraryItemId);
                item.Status = LibraryItemStatus.Removed;
                item.RemovedAt = now;
                break;
            }
        }

        request.Status = LibraryRequestStatus.Approved;
        request.ReviewedAt = now;
        request.ReviewedBy = _user.UserId;
        await _library.SaveChangesAsync();

        // Locked copies take the new version, or learn that the material left the library
        if (request.Type is LibraryRequestType.Update or LibraryRequestType.Remove && request.LibraryItemId is Guid itemId)
            _copySync?.SyncSource(SyncSourceType.Library, itemId);

        return LibraryRules.ToDto(request);
    }

    public async Task<LibraryRequestDto?> RejectAsync(Guid requestId, LibraryRejectionReason reason, string? comment)
    {
        if (!Enum.IsDefined(reason)) throw new BadRequestException("Unknown rejection reason");

        var request = await GetPendingAsync(requestId);
        if (request is null) return null;

        request.Status = LibraryRequestStatus.Rejected;
        request.RejectionReason = reason;
        request.ReviewComment = LibraryRules.NormalizeComment(comment);
        request.ReviewedAt = _time.GetUtcNow().UtcDateTime;
        request.ReviewedBy = _user.UserId;
        await _library.SaveChangesAsync();

        return LibraryRules.ToDto(request);
    }

    public async Task<LibraryItemSummaryDto?> PublishAsync(LibraryAdminPublishDto dto)
    {
        var userId = _user.UserId;
        var nickname = LibraryRules.NormalizeNickname(dto.AuthorNickname);
        var labels = LibraryLabels.Check(dto.Language, dto.Level, dto.ExamFormat, languageRequired: true);

        var material = await _library.GetMaterialForSnapshotAsync(dto.MaterialId, userId);
        if (material is null) return null;

        var snapshot = LibrarySnapshotMapper.FromMaterial(material);
        LibrarySnapshotKeys.Complete(snapshot, current: null);
        var item = NewItem(LibraryRules.ToCheckedDocument(snapshot), nickname, userId, material.Id, _time.GetUtcNow().UtcDateTime);
        LibraryRules.SetLabels(item, labels);

        await _library.AddItemAsync(item);
        await _library.SaveChangesAsync();

        return LibraryRules.ToSummaryDto(item, userId, isImported: false);
    }

    public async Task<LibraryAdminImportResultDto> ImportAsync(LibraryAdminImportDto dto)
    {
        var userId = _user.UserId;
        var nickname = LibraryRules.NormalizeNickname(dto.AuthorNickname);
        var (item, snapshot, keys) = await PrepareImportAsync(dto);
        var labels = ImportLabels(dto, item);

        // A wrong guess would move a learner's progress onto another question, so an unclear match stops the import
        if (keys.HasAmbiguous)
        {
            throw new ConflictException(
                $"{keys.Ambiguous.Count} elements match more than one element of the published version " +
                $"({string.Join("; ", keys.Ambiguous.Take(5))}). Give them keys in the file, or check the preview");
        }

        var document = LibraryRules.ToCheckedDocument(snapshot);
        var now = _time.GetUtcNow().UtcDateTime;
        var created = item is null;

        if (item is null)
        {
            item = NewItem(document, nickname, userId, materialId: null, now);
            await _library.AddItemAsync(item);
        }
        else
        {
            LibraryRules.Apply(item, snapshot, document);
            item.AuthorNickname = nickname;
            item.UpdatedAt = now;
            item.Version++;
        }
        LibraryRules.SetLabels(item, labels);

        await _library.SaveChangesAsync();
        if (!created) _copySync?.SyncSource(SyncSourceType.Library, item.Id);

        return new LibraryAdminImportResultDto
        {
            Item = LibraryRules.ToSummaryDto(item, userId, isImported: false),
            Created = created,
            Keys = LibraryKeyReportDto.From(keys),
        };
    }

    public async Task<LibraryAdminImportPreviewDto> PreviewImportAsync(LibraryAdminImportDto dto)
    {
        LibraryRules.NormalizeNickname(dto.AuthorNickname);
        var (item, snapshot, keys) = await PrepareImportAsync(dto);
        ImportLabels(dto, item);

        return new LibraryAdminImportPreviewDto
        {
            Title = snapshot.Title,
            Created = item is null,
            Keys = LibraryKeyReportDto.From(keys),
        };
    }

    public Task<List<LibraryCopyStatsDto>> GetCopyStatsAsync() => _library.GetCopyStatsAsync();

    public async Task<LibraryKeysReportDto> AssignKeysAsync(bool dryRun)
    {
        var report = new LibraryKeysReportDto { DryRun = dryRun };

        // One item at a time, each saved on its own: a failure leaves the items before it keyed and the rest as they were
        foreach (var itemId in await _library.GetPublishedItemIdsAsync())
        {
            var item = await _library.GetItemAsync(itemId);
            if (item is null) continue;

            report.Items++;
            var snapshot = LibrarySnapshotJson.FromDocument(item.Snapshot);

            if (LibrarySnapshotKeys.IsKeyed(snapshot))
            {
                report.AlreadyKeyed++;
                report.Details.Add(new LibraryKeysItemReportDto { ItemId = item.Id, Title = item.Title, AlreadyKeyed = true });
                continue;
            }

            // Matched to the author's rows, the keys are the ones the author's next update brings by itself
            var author = item.SourceMaterialId is Guid materialId
                ? await _library.GetMaterialForSnapshotAsync(materialId, item.AuthorUserId)
                : null;
            var keys = LibrarySnapshotKeys.Complete(
                snapshot, author is null ? null : LibrarySnapshotMapper.FromMaterial(author));

            report.Keyed++;
            report.FromAuthor += keys.Carried;
            report.New += keys.Created;
            report.Ambiguous += keys.Ambiguous.Count;
            report.Details.Add(new LibraryKeysItemReportDto
            {
                ItemId = item.Id,
                Title = item.Title,
                HasAuthorMaterial = author is not null,
                Keys = LibraryKeyReportDto.From(keys),
            });

            if (dryRun) continue;

            // Keys are not content: the version, the date and the counters stay
            item.Snapshot = LibrarySnapshotJson.ToDocument(snapshot);
            await _library.SaveChangesAsync();
        }

        return report;
    }

    // The checked file with keys for every element: the same title from the same owner is the same material, so
    // importing a corrected file keeps its address, counters and keys instead of making a twin
    private async Task<(LibraryItem? Item, LibrarySnapshot Snapshot, SnapshotKeyReport Keys)> PrepareImportAsync(
        LibraryAdminImportDto dto)
    {
        LibrarySnapshotValidator.EnsureValid(dto.Snapshot);

        // Read back the way it will be stored, so it compares with the published version on equal terms
        var snapshot = LibrarySnapshotJson.FromDocument(LibraryRules.ToCheckedDocument(dto.Snapshot));
        // An archived item takes the new version too and stays in the archive
        var item = await _library.GetOwnItemAsync(_user.UserId, dto.Snapshot.Title);
        var keys = LibrarySnapshotKeys.Complete(
            snapshot, item is null ? null : LibrarySnapshotJson.FromDocument(item.Snapshot));

        return (item, snapshot, keys);
    }

    // A file with labels sets them; a new version without any keeps those the material has. A new material needs a language
    private static LibraryLabels ImportLabels(LibraryAdminImportDto dto, LibraryItem? current) =>
        dto.Language is null && dto.Level is null && dto.ExamFormat is null && current?.Language is not null
            ? new LibraryLabels(current.Language, current.Level, current.ExamFormat)
            : LibraryLabels.Check(dto.Language, dto.Level, dto.ExamFormat, languageRequired: true);

    public async Task<LibraryItemSummaryDto?> SetLabelsAsync(Guid itemId, LibraryLabelsDto labels)
    {
        var item = await _library.GetItemAsync(itemId);
        if (!LibraryRules.IsServed(item)) return null;

        LibraryRules.SetLabels(item, LibraryLabels.Check(labels.Language, labels.Level, labels.ExamFormat, languageRequired: true));
        item.UpdatedAt = _time.GetUtcNow().UtcDateTime;
        await _library.SaveChangesAsync();

        return LibraryRules.ToSummaryDto(item, _user.UserId, isImported: false);
    }

    // From the library or from the archive: copies stop following it and are told the material is gone
    public async Task<bool> RemoveItemAsync(Guid itemId)
    {
        var item = await _library.GetItemAsync(itemId);
        if (!LibraryRules.IsServed(item)) return false;

        item.Status = LibraryItemStatus.Removed;
        item.RemovedAt = _time.GetUtcNow().UtcDateTime;
        await _library.SaveChangesAsync();
        _copySync?.SyncSource(SyncSourceType.Library, item.Id);

        return true;
    }

    // Hidden from the library: nobody new finds or adds it. Copies and groups made from it are not told anything,
    // they keep following it, so nothing changes for those who learn from it
    public async Task<LibraryItemSummaryDto?> ArchiveItemAsync(Guid itemId)
    {
        var item = await _library.GetItemAsync(itemId);
        if (item is null) return null;
        if (item.Status == LibraryItemStatus.Archived) return LibraryRules.ToSummaryDto(item, _user.UserId, isImported: false);
        if (item.Status != LibraryItemStatus.Published) return null;

        item.Status = LibraryItemStatus.Archived;
        item.ArchivedAt = _time.GetUtcNow().UtcDateTime;
        await _library.SaveChangesAsync();

        return LibraryRules.ToSummaryDto(item, _user.UserId, isImported: false);
    }

    // Back in the library as it was: the same address, counters and version
    public async Task<LibraryItemSummaryDto?> UnarchiveItemAsync(Guid itemId)
    {
        var item = await _library.GetItemAsync(itemId);
        if (item is null) return null;
        if (item.Status == LibraryItemStatus.Published) return LibraryRules.ToSummaryDto(item, _user.UserId, isImported: false);
        if (item.Status != LibraryItemStatus.Archived) return null;

        // A title the owner published again while this one was archived would become a twin
        if (await _library.GetOwnItemAsync(item.AuthorUserId, item.Title) is { Status: LibraryItemStatus.Published } twin && twin.Id != item.Id)
            throw new ConflictException("A material with this title is already in the library");

        item.Status = LibraryItemStatus.Published;
        item.ArchivedAt = null;
        await _library.SaveChangesAsync();

        return LibraryRules.ToSummaryDto(item, _user.UserId, isImported: false);
    }

    private async Task<LibraryRequest?> GetPendingAsync(Guid requestId)
    {
        var request = await _library.GetRequestAsync(requestId);
        if (request is null) return null;

        if (request.Status != LibraryRequestStatus.Pending)
            throw new ConflictException("This request was already handled");

        return request;
    }

    private async Task<LibraryItem> GetPublishedAsync(Guid? itemId)
    {
        var item = itemId is Guid id ? await _library.GetItemAsync(id) : null;

        return item is { Status: LibraryItemStatus.Published }
            ? item
            : throw new ConflictException("The library material is no longer published");
    }

    private static LibraryItem NewItem(
        System.Text.Json.JsonDocument snapshotDocument, string nickname, Guid authorId, Guid? materialId, DateTime now)
    {
        var snapshot = LibrarySnapshotJson.FromDocument(snapshotDocument);

        var item = new LibraryItem
        {
            Id = Guid.NewGuid(),
            Title = snapshot.Title,
            Type = snapshot.Type,
            AuthorNickname = nickname,
            AuthorUserId = authorId,
            SourceMaterialId = materialId,
            // Own copy, independent from the request row
            Snapshot = LibrarySnapshotJson.ToDocument(snapshot),
            Status = LibraryItemStatus.Published,
            PublishedAt = now,
            UpdatedAt = now,
        };

        LibraryRules.Apply(item, snapshot, item.Snapshot);
        return item;
    }
}

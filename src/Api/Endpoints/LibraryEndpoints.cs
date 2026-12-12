using Microsoft.AspNetCore.Mvc;
using Api.Common;
using Application.DTOs.Library;
using Application.Interfaces;
using Domain.Utility.Admin;
using Domain.Utility.Library;
using Domain.Utility.Material;

namespace Api.Endpoints;

public static class LibraryEndpoints
{
    public static void MapLibraryEndpoints(this WebApplication app)
    {
        var library = app.MapGroup("api/library")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        // Reading is open to everyone; adding a material and sending requests need an account
        library.MapGet("/", List).AllowAnonymous();
        library.MapGet("/{itemId:guid}", Get).AllowAnonymous();
        library.MapPost("/{itemId:guid}/import", Import);
        library.MapPost("/{itemId:guid}/start", Start);
        library.MapGet("/requests", MyRequests);
        library.MapPost("/requests", CreateRequest);
        library.MapDelete("/requests/{requestId:guid}", CancelRequest);

        // The owner's side, for the admin panel: nothing here is open to other users
        var admin = app.MapGroup("api/admin/library")
            .RequireAuthorization(AdminAccess.Policy)
            .RequireRateLimiting("api");

        admin.MapGet("/requests", AdminRequests);
        admin.MapGet("/requests/{requestId:guid}", AdminRequest);
        admin.MapPost("/requests/{requestId:guid}/approve", Approve);
        admin.MapPost("/requests/{requestId:guid}/reject", Reject);
        // The owner's list sees the archive too; the public list above never does
        admin.MapGet("/items", AdminItems);
        admin.MapPost("/items", Publish);
        admin.MapPost("/items/import", ImportItem)
            .WithBodyLimit(RequestLimits.LibraryImportBodyBytes);
        admin.MapPost("/items/import/preview", PreviewImportItem)
            .WithBodyLimit(RequestLimits.LibraryImportBodyBytes);
        admin.MapDelete("/items/{itemId:guid}", Remove);
        admin.MapPost("/items/{itemId:guid}/archive", Archive);
        admin.MapPost("/items/{itemId:guid}/unarchive", Unarchive);
        admin.MapPut("/items/{itemId:guid}/labels", SetLabels);
        // Once, for snapshots published before keys: a dry run by default, the real run must say so
        admin.MapPost("/keys", AssignKeys);
        admin.MapGet("/copies", CopyStats);
        // Once, for copies made before locking: a dry run by default, the real run must say so
        admin.MapPost("/copies/lock", LockCopies);

        static async Task<IResult> List(
            ILibraryService service, string? search = null, MaterialType? type = null, int page = 1, int pageSize = 24,
            string? language = null) =>
            TypedResults.Ok(await service.ListAsync(search, type, page, pageSize, language));

        static async Task<IResult> Get(Guid itemId, ILibraryService service) =>
            await service.GetAsync(itemId) is { } item ? TypedResults.Ok(item) : TypedResults.NotFound();

        static async Task<IResult> Import(Guid itemId, ILibraryService service) =>
            await service.ImportAsync(itemId) is { } material ? TypedResults.Ok(material) : TypedResults.NotFound();

        static async Task<IResult> Start(Guid itemId, ILibraryService service) =>
            await service.StartAsync(itemId) is { } start ? TypedResults.Ok(start) : TypedResults.NotFound();

        static async Task<IResult> MyRequests(ILibraryService service) =>
            TypedResults.Ok(await service.GetMyRequestsAsync());

        static async Task<IResult> CreateRequest(LibraryRequestCreateDto dto, ILibraryService service) =>
            TypedResults.Ok(await service.CreateRequestAsync(dto));

        static async Task<IResult> CancelRequest(Guid requestId, ILibraryService service) =>
            await service.CancelRequestAsync(requestId) ? TypedResults.NoContent() : TypedResults.NotFound();

        static async Task<IResult> AdminItems(
            ILibraryAdminService service, bool archived = false, string? search = null, int page = 1, int pageSize = 24) =>
            TypedResults.Ok(await service.ListItemsAsync(archived, search, page, pageSize));

        static async Task<IResult> AdminRequests(ILibraryAdminService service, LibraryRequestStatus? status = LibraryRequestStatus.Pending) =>
            TypedResults.Ok(await service.GetRequestsAsync(status));

        static async Task<IResult> AdminRequest(Guid requestId, ILibraryAdminService service) =>
            await service.GetRequestAsync(requestId) is { } request ? TypedResults.Ok(request) : TypedResults.NotFound();

        // Every decision goes to the audit log
        // The body is optional: without it the author's suggested labels are taken
        static async Task<IResult> Approve(
            Guid requestId, ILibraryAdminService service, IAdminAudit audit, [FromBody] LibraryLabelsDto? labels = null)
        {
            if (await service.ApproveAsync(requestId, labels) is not { } request) return TypedResults.NotFound();

            await audit.RecordAsync(AdminAction.ApproveRequest, request.Id, $"{request.Type}: {request.Title}");
            return TypedResults.Ok(request);
        }

        static async Task<IResult> Reject(Guid requestId, LibraryRejectDto dto, ILibraryAdminService service, IAdminAudit audit)
        {
            if (await service.RejectAsync(requestId, dto.Reason, dto.Comment) is not { } request) return TypedResults.NotFound();

            await audit.RecordAsync(AdminAction.RejectRequest, request.Id, $"{request.Type}: {request.Title} ({dto.Reason})");
            return TypedResults.Ok(request);
        }

        static async Task<IResult> SetLabels(Guid itemId, LibraryLabelsDto labels, ILibraryAdminService service, IAdminAudit audit)
        {
            if (await service.SetLabelsAsync(itemId, labels) is not { } item) return TypedResults.NotFound();

            await audit.RecordAsync(AdminAction.SetLibraryLabels, item.Id, $"{item.Title}: {item.Language} {item.Level} {item.ExamFormat}".Trim());
            return TypedResults.Ok(item);
        }

        static async Task<IResult> Publish(LibraryAdminPublishDto dto, ILibraryAdminService service, IAdminAudit audit)
        {
            if (await service.PublishAsync(dto) is not { } item) return TypedResults.NotFound();

            await audit.RecordAsync(AdminAction.PublishItem, item.Id, item.Title);
            return TypedResults.Ok(item);
        }

        static async Task<IResult> ImportItem(LibraryAdminImportDto dto, ILibraryAdminService service, IAdminAudit audit)
        {
            var result = await service.ImportAsync(dto);

            await audit.RecordAsync(
                AdminAction.PublishItem, result.Item.Id, $"{(result.Created ? "Import" : "Re-import")}: {result.Item.Title}");
            return TypedResults.Ok(result);
        }

        static async Task<IResult> PreviewImportItem(LibraryAdminImportDto dto, ILibraryAdminService service) =>
            TypedResults.Ok(await service.PreviewImportAsync(dto));

        static async Task<IResult> LockCopies(
            Application.Sync.ILibraryCopyLockService service, IAdminAudit audit, CancellationToken cancellationToken,
            bool dryRun = true)
        {
            var report = await service.LockExistingAsync(dryRun, cancellationToken);

            if (!dryRun)
            {
                await audit.RecordAsync(AdminAction.LockLibraryCopies, null,
                    $"Copies {report.Copies}: {report.Locked} locked, {report.Modified} changed, {report.Ambiguous} unclear, {report.Failed} failed");
            }

            return TypedResults.Ok(report);
        }

        static async Task<IResult> CopyStats(ILibraryAdminService service) =>
            TypedResults.Ok(await service.GetCopyStatsAsync());

        static async Task<IResult> AssignKeys(ILibraryAdminService service, IAdminAudit audit, bool dryRun = true)
        {
            var report = await service.AssignKeysAsync(dryRun);

            if (!dryRun)
            {
                await audit.RecordAsync(AdminAction.AssignLibraryKeys, null,
                    $"Keyed {report.Keyed} of {report.Items}: {report.FromAuthor} from the author, {report.New} new, {report.Ambiguous} unclear");
            }

            return TypedResults.Ok(report);
        }

        static async Task<IResult> Remove(Guid itemId, ILibraryAdminService service, IAdminAudit audit)
        {
            if (!await service.RemoveItemAsync(itemId)) return TypedResults.NotFound();

            await audit.RecordAsync(AdminAction.RemoveItem, itemId);
            return TypedResults.NoContent();
        }

        static async Task<IResult> Archive(Guid itemId, ILibraryAdminService service, IAdminAudit audit)
        {
            if (await service.ArchiveItemAsync(itemId) is not { } item) return TypedResults.NotFound();

            await audit.RecordAsync(AdminAction.ArchiveItem, item.Id, item.Title);
            return TypedResults.Ok(item);
        }

        static async Task<IResult> Unarchive(Guid itemId, ILibraryAdminService service, IAdminAudit audit)
        {
            if (await service.UnarchiveItemAsync(itemId) is not { } item) return TypedResults.NotFound();

            await audit.RecordAsync(AdminAction.UnarchiveItem, item.Id, item.Title);
            return TypedResults.Ok(item);
        }
    }
}

using Application.DTOs.Library;
using Application.DTOs.Material;
using Domain.Utility.Material;

namespace Application.Interfaces;

public interface ILibraryService
{
    Task<LibraryPageDto> ListAsync(string? search, MaterialType? type, int page, int pageSize, string? language = null);

    Task<LibraryItemDto?> GetAsync(Guid itemId);

    // A copy among the user's materials, marked as imported from the library
    Task<MaterialResponseDto?> ImportAsync(Guid itemId);

    // The material to start learning from: the copy the user already has, or a new one
    Task<LibraryStartDto?> StartAsync(Guid itemId);

    Task<List<LibraryRequestDto>> GetMyRequestsAsync();

    Task<LibraryRequestDto> CreateRequestAsync(LibraryRequestCreateDto dto);

    Task<bool> CancelRequestAsync(Guid requestId);
}

// Only for the library owner (admin): nobody else publishes or takes materials down
public interface ILibraryAdminService
{
    Task<List<LibraryRequestDetailsDto>> GetRequestsAsync(Domain.Utility.Library.LibraryRequestStatus? status);

    Task<LibraryRequestDetailsDto?> GetRequestAsync(Guid requestId);

    // The labels given here win; without them the author's suggestion, then the item's own, are used
    Task<LibraryRequestDto?> ApproveAsync(Guid requestId, LibraryLabelsDto? labels = null);

    // Language, level and exam of a published material
    Task<LibraryItemSummaryDto?> SetLabelsAsync(Guid itemId, LibraryLabelsDto labels);

    Task<LibraryRequestDto?> RejectAsync(Guid requestId, Domain.Utility.Library.LibraryRejectionReason reason, string? comment);

    // The owner's own material goes to the library at once
    Task<LibraryItemSummaryDto?> PublishAsync(LibraryAdminPublishDto dto);

    // A ready material from a file goes to the library at once; the same title updates it
    Task<LibraryAdminImportResultDto> ImportAsync(LibraryAdminImportDto dto);

    // What ImportAsync would do with the file, nothing saved
    Task<LibraryAdminImportPreviewDto> PreviewImportAsync(LibraryAdminImportDto dto);

    // Gives keys to the published snapshots made before keys; a dry run only reports
    Task<LibraryKeysReportDto> AssignKeysAsync(bool dryRun);

    Task<List<LibraryCopyStatsDto>> GetCopyStatsAsync();

    Task<bool> RemoveItemAsync(Guid itemId);
}

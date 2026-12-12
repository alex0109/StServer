using Application.Library;
using Domain.Utility.Library;
using Domain.Utility.Material;

namespace Application.DTOs.Library;

public class LibraryItemSummaryDto
{
    public Guid Id { get; set; }
    public required string Title { get; set; }
    public MaterialType Type { get; set; }
    public required string AuthorNickname { get; set; }
    public int NotesCount { get; set; }
    public int QuestionsCount { get; set; }
    public int DictionariesCount { get; set; }
    public int WordsCount { get; set; }
    public int ImportsCount { get; set; }
    public string? Language { get; set; }
    public string? Level { get; set; }
    public string? ExamFormat { get; set; }
    public DateTime PublishedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    // The current user is its author
    public bool IsMine { get; set; }
    // The current user already has a copy
    public bool IsImported { get; set; }
    // "Start learning" opens a material the user already has: a copy, or for the author the original they sent.
    // An author without either (an admin who imported the file, or whose original is deleted) gets a new copy
    public bool HasMaterial { get; set; }
    // Only in the admin list: when the owner put it in the archive. The public library never shows archived items
    public DateTime? ArchivedAt { get; set; }
}

public class LibraryItemDto : LibraryItemSummaryDto
{
    public required LibrarySnapshot Content { get; set; }
    // The author's request about this item waiting for review, if any
    public LibraryRequestType? PendingRequest { get; set; }
}

// Where "Start learning" leads: the user's material, made now or found among their materials
public class LibraryStartDto
{
    public Guid MaterialId { get; set; }
    public bool IsNew { get; set; }
}

public class LibraryPageDto
{
    public List<LibraryItemSummaryDto> Items { get; set; } = [];
    public int Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class LibraryRequestDto
{
    public Guid Id { get; set; }
    public LibraryRequestType Type { get; set; }
    public LibraryRequestStatus Status { get; set; }
    public Guid? MaterialId { get; set; }
    public Guid? LibraryItemId { get; set; }
    public required string Title { get; set; }
    public MaterialType MaterialType { get; set; }
    public required string AuthorNickname { get; set; }
    public string? Comment { get; set; }
    public LibraryRejectionReason? RejectionReason { get; set; }
    public string? ReviewComment { get; set; }
    // What the author suggests
    public string? Language { get; set; }
    public string? Level { get; set; }
    public string? ExamFormat { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }
}

// For the reviewer: who sent it and exactly what would be published
public class LibraryRequestDetailsDto : LibraryRequestDto
{
    public Guid UserId { get; set; }
    public LibrarySnapshot? Content { get; set; }
}

public class LibraryRequestCreateDto
{
    public LibraryRequestType Type { get; set; }
    // Publish and update: the author's material to copy
    public Guid? MaterialId { get; set; }
    // Update and remove: the library material it is about
    public Guid? LibraryItemId { get; set; }
    // Shown as the author; taken from the library material for removals
    public string? AuthorNickname { get; set; }
    public string? Comment { get; set; }
    // Labels the author suggests for publish and update requests
    public string? Language { get; set; }
    public string? Level { get; set; }
    public string? ExamFormat { get; set; }
}

// The labels a material gets in the library
public class LibraryLabelsDto
{
    public string? Language { get; set; }
    public string? Level { get; set; }
    public string? ExamFormat { get; set; }
}

public class LibraryRejectDto
{
    public LibraryRejectionReason Reason { get; set; } = LibraryRejectionReason.Other;
    public string? Comment { get; set; }
}

public class LibraryAdminPublishDto : LibraryLabelsDto
{
    public Guid MaterialId { get; set; }
    public string? AuthorNickname { get; set; }
}

// A ready material from a file, with no material in anyone's account behind it
public class LibraryAdminImportDto : LibraryLabelsDto
{
    public required LibrarySnapshot Snapshot { get; set; }
    public string? AuthorNickname { get; set; }
}

public class LibraryAdminImportResultDto
{
    public required LibraryItemSummaryDto Item { get; set; }
    // False when a material with this title was already there and got updated
    public bool Created { get; set; }
    // How the elements got their keys, so copies keep progress across versions
    public LibraryKeyReportDto? Keys { get; set; }
}

// What an import would do, nothing saved
public class LibraryAdminImportPreviewDto
{
    public required string Title { get; set; }
    // True when there is no published material with this title yet
    public bool Created { get; set; }
    public required LibraryKeyReportDto Keys { get; set; }
}

public class LibraryKeyReportDto
{
    // Elements that kept the key of the current version
    public int Kept { get; set; }
    // Elements without a known key that matched one element of the current version by content and took its key
    public int Carried { get; set; }
    // New elements, and elements that matched nothing
    public int Created { get; set; }
    // Elements that matched several elements of the current version: never guessed
    public List<string> Ambiguous { get; set; } = [];

    public static LibraryKeyReportDto From(SnapshotKeyReport report) => new()
    {
        Kept = report.Kept,
        Carried = report.Carried,
        Created = report.Created,
        Ambiguous = [..report.Ambiguous],
    };
}

// How the copies of one library item stand, for the admin panel
public class LibraryCopyStatsDto
{
    public Guid ItemId { get; set; }
    public int Version { get; set; }
    // Locked copies that follow the item
    public int Locked { get; set; }
    // Locked copies behind the item's version: an update has not reached them yet
    public int Lagging { get; set; }
    // Copies their learners made their own
    public int Unlocked { get; set; }
    // Copies that follow nothing: added before locking, or whose source is gone
    public int Free { get; set; }
    public DateTime? LastSyncedAt { get; set; }
}

// Library copies made before locking: which still match the library and are locked, which stay as they are
public class LibraryCopyLockReportDto
{
    public bool DryRun { get; set; }
    public int Items { get; set; }
    // Items whose snapshot has no keys yet: their copies wait for the key task
    public int ItemsWithoutKeys { get; set; }
    public int Copies { get; set; }
    // Locked, or to be locked in a dry run
    public int Locked { get; set; }
    // Changed by the learner or of an older version: they stay the learner's as they are
    public int Modified { get; set; }
    // Could match in more than one way: left for a person to decide
    public int Ambiguous { get; set; }
    public int Failed { get; set; }
    // Changed and unclear copies, with why; the first ones only
    public List<LibraryCopyLockDetailDto> Details { get; set; } = [];
}

public class LibraryCopyLockDetailDto
{
    public Guid MaterialId { get; set; }
    public Guid ItemId { get; set; }
    public required string ItemTitle { get; set; }
    public required string Status { get; set; }
    public List<string> Reasons { get; set; } = [];
}

// Keys given once to the library's snapshots made before keys existed
public class LibraryKeysReportDto
{
    public bool DryRun { get; set; }
    public int Items { get; set; }
    public int AlreadyKeyed { get; set; }
    public int Keyed { get; set; }
    // Elements that got the key of the author's row they match, so the author's next update keeps it
    public int FromAuthor { get; set; }
    // Elements that got a new key: no author material, no match, or several matches
    public int New { get; set; }
    public int Ambiguous { get; set; }
    public List<LibraryKeysItemReportDto> Details { get; set; } = [];
}

public class LibraryKeysItemReportDto
{
    public Guid ItemId { get; set; }
    public required string Title { get; set; }
    public bool AlreadyKeyed { get; set; }
    // False when the author's material is gone, or the item came from a file
    public bool HasAuthorMaterial { get; set; }
    public LibraryKeyReportDto? Keys { get; set; }
}

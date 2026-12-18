namespace Domain.Utility.Library;

public enum LibraryItemStatus
{
    Published = 1,
    // Taken out of the library: hidden, copies already imported stay with their owners
    Removed = 2,
    // Put away by the owner: hidden from the library and can come back. Copies and groups made from it
    // keep following it, so it still serves them
    Archived = 3,
}

// The marker of a request: what the author asks the library owner to do
public enum LibraryRequestType
{
    Publish = 1,
    Update = 2,
    Remove = 3,
}

public enum LibraryRequestStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
}

// Why a request was declined: the author sees it in their language
public enum LibraryRejectionReason
{
    // Not suitable content: off-topic, low quality, copied, unsafe
    Content = 1,
    Title = 2,
    Nickname = 3,
    Other = 4,
}

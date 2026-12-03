namespace Application.Constants;

// What a limit counts, together with the owner id it forms the lock key
public enum LimitScope
{
    Materials = 1,
    Tags = 2,
    Questions = 3,
    Notes = 4,
    Dictionaries = 5,
    DictionaryEntries = 6,
    AiUsage = 7,
    Feedback = 8,
    LibraryRequests = 9,
    // Not a limit: one update of a locked copy at a time, keyed by the copy
    CopySync = 10,
    // Groups one user owns, keyed by the user
    Groups = 11,
    // Joining one group, keyed by the group: the last free place goes to one person only
    GroupJoin = 12,
}

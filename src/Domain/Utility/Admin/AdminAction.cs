namespace Domain.Utility.Admin;

// What the library owner did in the admin panel, for the audit log
public enum AdminAction
{
    SignIn = 1,
    ApproveRequest = 2,
    RejectRequest = 3,
    PublishItem = 4,
    RemoveItem = 5,

    // Not an admin action: a user deleted their own account. Kept here so the owner sees erasures in one log
    AccountDeleted = 6,

    // Plans given or taken back by hand, e.g. Plus for beta testers
    GrantSubscription = 7,
    RevokeSubscription = 8,

    // Promo codes made in the billing provider, and switched off there
    CreatePromoCodes = 9,
    DeactivatePromoCodes = 10,

    // Library topics for essays
    CreateEssayPrompt = 11,
    UpdateEssayPrompt = 12,
    DeleteEssayPrompt = 13,
    // The move of essay notes to essays, started by hand
    MigrateEssayNotes = 14,
    // Essay notes deleted after their essays were checked
    DeleteMovedEssayNotes = 15,
    // Keys given once to library snapshots made before keys, so copies can follow updates
    AssignLibraryKeys = 16,
    // Library copies made before locking, locked when they still match the library
    LockLibraryCopies = 17,
    // Language, level and exam of a library material
    SetLibraryLabels = 18,
    // A library material hidden from the library without taking it from those who have it, and brought back
    ArchiveItem = 19,
    UnarchiveItem = 20,
    // Stuart's chat switched back on for a user before the 24-hour block ran out
    UnblockStuart = 21,
}

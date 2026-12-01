using Application.Exceptions;
using Application.Interfaces;
using Domain.Entities;

namespace Application.Sync;

// The one rule of locked copies: what came from the source (a row with a source key) can't be changed or deleted
// while the copy follows it. The user's own rows, and personal fields like status, deadline, subjects or an archived
// word, stay theirs. Checked in the services, so every way to a row (single, bulk or AI) goes through it
public static class SyncedContent
{
    public const string LockedMessage =
        "This part comes from the library and can't be changed while your copy follows it. Make the copy your own to edit it";

    public static bool IsLocked(Material material) => material.LockedAt is not null;

    // Title, type, link and text of the material itself
    public static void EnsureMaterialEditable(Material material)
    {
        if (IsLocked(material)) throw new ForbiddenException(LockedMessage);
    }

    public static async Task EnsureEditableAsync(ICopyLocks? locks, Guid? sourceKey, Guid materialId)
    {
        if (sourceKey is null || locks is null) return;
        if (await locks.IsMaterialLockedAsync(materialId)) throw new ForbiddenException(LockedMessage);
    }

    public static async Task EnsureEntryEditableAsync(ICopyLocks? locks, Guid? sourceKey, Guid dictionaryId)
    {
        if (sourceKey is null || locks is null) return;
        if (await locks.IsDictionaryLockedAsync(dictionaryId)) throw new ForbiddenException(LockedMessage);
    }
}

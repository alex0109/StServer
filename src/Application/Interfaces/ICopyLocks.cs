namespace Application.Interfaces;

// Whether a material is a locked copy, read straight from the database: asked only for rows that came from a source
public interface ICopyLocks
{
    Task<bool> IsMaterialLockedAsync(Guid materialId);

    Task<bool> IsDictionaryLockedAsync(Guid dictionaryId);
}

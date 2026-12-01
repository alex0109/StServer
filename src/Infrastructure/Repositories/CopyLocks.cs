using Application.Interfaces;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class CopyLocks : ICopyLocks
{
    private readonly AppDbContext _db;

    public CopyLocks(AppDbContext db)
    {
        _db = db;
    }

    public Task<bool> IsMaterialLockedAsync(Guid materialId) =>
        _db.Materials.AnyAsync(m => m.Id == materialId && m.LockedAt != null);

    public Task<bool> IsDictionaryLockedAsync(Guid dictionaryId) =>
        _db.Dictionaries.AnyAsync(d => d.Id == dictionaryId && d.Material.LockedAt != null);
}

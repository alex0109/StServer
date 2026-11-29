using Application.Interfaces;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class ShareCardRepository : IShareCardRepository
{
    private readonly AppDbContext _db;

    public ShareCardRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task AddAsync(ShareCard card) => await _db.ShareCards.AddAsync(card);

    public Task<ShareCard?> GetAsync(Guid id, Guid userId) =>
        _db.ShareCards.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId);

    public Task<List<ShareCard>> GetAllAsync(Guid userId) =>
        _db.ShareCards.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();

    public Task<ShareCard?> GetActiveBySlugAsync(string slug) =>
        _db.ShareCards.AsNoTracking().FirstOrDefaultAsync(x => x.PublicSlug == slug && x.RevokedAt == null);

    public Task<bool> SlugExistsAsync(string slug) => _db.ShareCards.AnyAsync(x => x.PublicSlug == slug);

    public Task<int> CountActiveAsync(Guid userId) => _db.ShareCards.CountAsync(x => x.UserId == userId && x.RevokedAt == null);

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}

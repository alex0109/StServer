using Domain.Entities;

namespace Application.Interfaces;

public interface IShareCardRepository
{
    Task AddAsync(ShareCard card);
    Task<ShareCard?> GetAsync(Guid id, Guid userId);
    Task<List<ShareCard>> GetAllAsync(Guid userId);
    // Revoked cards are never found here
    Task<ShareCard?> GetActiveBySlugAsync(string slug);
    Task<bool> SlugExistsAsync(string slug);
    Task<int> CountActiveAsync(Guid userId);
    Task SaveChangesAsync();
}

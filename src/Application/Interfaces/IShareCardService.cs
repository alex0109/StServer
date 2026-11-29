using System.Text.Json;
using Application.DTOs.ShareCard;

namespace Application.Interfaces;

public interface IShareCardService
{
    // Null when cards are off for the user or a material or milestone isn't theirs
    Task<ShareCardDto?> CreateAsync(ShareCardCreateDto dto);
    // The snapshot the card would get now, without saving anything
    Task<JsonDocument?> PreviewAsync(ShareCardCreateDto dto);
    Task<List<ShareCardDto>?> GetAllAsync();
    // False when there is no such card of the user; revoking twice is fine
    Task<bool> RevokeAsync(Guid id);
    // Anyone may ask; null for an unknown or revoked card
    Task<PublicShareCardDto?> GetPublicAsync(string slug);
}

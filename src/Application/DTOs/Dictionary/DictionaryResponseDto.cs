using System.ComponentModel.DataAnnotations;

namespace Application.DTOs.Dictionary;

public class DictionaryResponseDto
{
    // Came from the source the copy follows; in a locked copy it can't be changed or deleted
    public bool IsSynced { get; set; }
    public Guid Id { get; set; }
    public Guid MaterialId { get; set; }
    [MaxLength(70)]
    public required string Title { get; set; }
    public string? Description { get; set; }
    // A language code; null means the profile's study language
    public string? Language { get; set; }
    public List<DictionaryEntryResponseDto>? Entries { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
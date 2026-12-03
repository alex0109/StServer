using Domain.Utility.Material;
using System.ComponentModel.DataAnnotations;

namespace Application.DTOs.Material;

public class MaterialCreateDto
{
    [MaxLength(70)]
    public required string Title { get; set; }
    public required MaterialType Type { get; set; }
    public required MaterialStatus Status { get; set; }
    // Made by the client once per "create": a retried request gets the same material, not a second one
    public Guid? RequestId { get; set; }
    // The interface language the template's texts are written in; the profile's when left out
    [MaxLength(8)]
    public string? Locale { get; set; }
}

// A new material with what its template made and where to open it
public class MaterialCreateResponseDto : MaterialResponseDto
{
    public MaterialFirstScreen FirstScreen { get; set; }
    public Guid? StartNoteId { get; set; }
    public Guid? StartDictionaryId { get; set; }
}

public class MaterialTypeInfoDto
{
    public MaterialType Type { get; set; }
    public MaterialTemplate Template { get; set; }
    public MaterialFirstScreen FirstScreen { get; set; }
}
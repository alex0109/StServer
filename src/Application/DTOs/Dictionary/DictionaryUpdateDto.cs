using System.ComponentModel.DataAnnotations;

namespace Application.DTOs.Dictionary;

public class DictionaryUpdateDto
{
    [MaxLength(70)]
    public string? Title { get; set; }
    [MaxLength(500)]
    public string? Description { get; set; }
}
// A code from the language list; null or empty goes back to the profile's study language
public class DictionaryLanguageDto
{
    public string? Language { get; set; }
}

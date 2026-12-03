using Application.DTOs.Tag;
using Domain.Utility.Material;
using System.ComponentModel.DataAnnotations;
using Application.DTOs.Note;

namespace Application.DTOs.Material;

public class MaterialResponseDto
{
    public Guid Id { get; set; }
    public Guid? AssessmentId { get; set; }
    [MaxLength(70)]
    public required string Title { get; set; }
    public required MaterialType Type { get; set; }
    public List<TagResponseDto>? MaterialTags { get; set; }
    public List<NoteResponseDto>? Notes { get; set; }
    public string? Link { get; set; }
    public RichTextDocument.RichTextDocument? Content { get; set; }
    public required MaterialStatus Status { get; set; }
    public required bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int Version { get; set; }
    public bool IsImported { get; set; }
    // Imported from the global library (not from a share link)
    public bool IsFromLibrary { get; set; }
    // A copy that follows the library: its library rows can't be edited, updates come in
    public bool IsLocked { get; set; }
    // The library material it was added from, also after it was made the user's own
    public Guid? LibraryItemId { get; set; }
    // A locked copy whose library material was removed: it keeps what it has, no more updates come
    public bool SourceRemoved { get; set; }
    // A copy that follows a group owner's material (not the library); SourceRemoved then means the group ended or was left
    public bool IsFromGroup { get; set; }
    public DateTime? ImportedAt { get; set; }
    public DateOnly? Deadline { get; set; }
}
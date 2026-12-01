using System.Text.Json;
using Domain.Utility.Note;

namespace Application.DTOs.Note;

public class NoteResponseDto
{
    // Came from the source the copy follows; in a locked copy it can't be changed or deleted
    public bool IsSynced { get; set; }
    public Guid Id { get; set; }
    public Guid MaterialId { get; set; }
    public required string Title { get; set; }
    public NoteType Type { get; set; }
    public RichTextDocument.RichTextDocument? TextContent { get; set; }
    public JsonDocument? DrawingContent { get; set; }
    // An essay note left from before the essays section: where its essay is now
    public Guid? MovedToEssayId { get; set; }
    public int Order { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

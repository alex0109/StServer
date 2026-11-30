using System.Text.Json;
using Domain.Utility.Note;

namespace Application.DTOs.Note;

public class NoteResponseDto
{
    public Guid Id { get; set; }
    public Guid MaterialId { get; set; }
    public required string Title { get; set; }
    public NoteType Type { get; set; }
    public RichTextDocument.RichTextDocument? TextContent { get; set; }
    public JsonDocument? DrawingContent { get; set; }
    // Essays only
    public string? EssayTask { get; set; }
    public string? EssayFormat { get; set; }
    public EssayReviewDto? EssayReview { get; set; }
    // Set when the essays section is on and this essay note was moved there
    public Guid? MovedToEssayId { get; set; }
    public int Order { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

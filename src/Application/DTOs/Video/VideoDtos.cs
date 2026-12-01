namespace Application.DTOs.Video;

public record VideoSegmentDto(double Start, string Text);

// Subtitles of the material's YouTube video
public record MaterialVideoDto(
    string VideoId,
    string Language,
    IReadOnlyList<VideoSegmentDto> Segments,
    bool IsClipped,
    DateTime UpdatedAt,
    // Set when the material's link changed after the subtitles were made (an update of a locked copy)
    DateTime? StaleAt = null);

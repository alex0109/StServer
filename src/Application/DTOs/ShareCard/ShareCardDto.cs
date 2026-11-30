using System.Text.Json;
using Domain.Utility.Share;

namespace Application.DTOs.ShareCard;

public class ShareCardCreateDto
{
    public ShareCardTemplate Template { get; set; }
    public List<Guid> MaterialIds { get; set; } = [];
    // Nothing is shown unless it is listed here
    public List<HistoryMetric> VisibleMetrics { get; set; } = [];
    public bool ShowDisplayName { get; set; }
    public bool HideExactNumbers { get; set; }
    // The milestone of a milestone card
    public Guid? MilestoneId { get; set; }
    // The month ("2026-11") or year ("2026") of a recap
    public string? Period { get; set; }
    // The essay of an essay progress card
    public Guid? EssayId { get; set; }
}

// The author's view of their card
public class ShareCardDto
{
    public required Guid Id { get; init; }
    public required string Slug { get; init; }
    public required ShareCardTemplate Template { get; init; }
    public required List<Guid> MaterialIds { get; init; }
    public required List<HistoryMetric> VisibleMetrics { get; init; }
    public required bool ShowDisplayName { get; init; }
    public required bool HideExactNumbers { get; init; }
    public required JsonDocument Snapshot { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? RevokedAt { get; init; }
}

// What anyone with the link gets: the frozen snapshot and nothing else
public class PublicShareCardDto
{
    public required string Slug { get; init; }
    public required ShareCardTemplate Template { get; init; }
    public required JsonDocument Snapshot { get; init; }
    public required DateTime CreatedAt { get; init; }
}

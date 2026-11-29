using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Domain.Utility.Share;

namespace Domain.Entities;

// A picture of someone's progress they chose to share. The snapshot is made once, at creation, and never
// changes: the public page and the image are drawn from it only, never from live data
public class ShareCard
{
    public const int SlugLength = 24;

    public Guid Id { get; set; }
    // Random and unguessable, the only key the public page knows
    [MaxLength(SlugLength)]
    public required string PublicSlug { get; set; }
    public Guid UserId { get; set; }
    public ShareCardTemplate Template { get; set; }
    // No foreign keys: a card outlives the materials it was made from, its snapshot holds what it shows
    public List<Guid> MaterialIds { get; set; } = [];
    public List<HistoryMetric> VisibleMetrics { get; set; } = [];
    public bool ShowDisplayName { get; set; }
    public bool HideExactNumbers { get; set; }
    public required JsonDocument Snapshot { get; set; }
    public required DateTime CreatedAt { get; set; }
    // Revoked cards are gone for everyone else: the public page answers "not found"
    public DateTime? RevokedAt { get; set; }
}

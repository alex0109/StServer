using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Domain.Utility.Activity;

namespace Domain.Entities;

// Append-only log of what a user did on a material, the source of its history. It goes with the material,
// but not with a word or a question: deleting one doesn't shrink the history. Written in the same save
// as the action itself, so a failed action leaves nothing
public class MaterialActivityEvent
{
    public const int MaxDedupeKeyLength = 128;

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid MaterialId { get; set; }
    public Material Material { get; set; } = null!;
    public MaterialActivityType Type { get; set; }
    // When it happened, by the server's clock (the source row's own time for backfilled events)
    public required DateTime OccurredAt { get; set; }
    // Small facts of the event, a different record per type; never text the user wrote
    public JsonDocument? Payload { get; set; }
    // Built from the id of the row the action created, so a retry or a second backfill adds nothing
    [MaxLength(MaxDedupeKeyLength)]
    public required string DedupeKey { get; set; }
    // Reconstructed from older rows, not recorded when it happened
    public bool IsBackfilled { get; set; }
    public required DateTime CreatedAt { get; set; }
}

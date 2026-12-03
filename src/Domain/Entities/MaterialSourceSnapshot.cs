using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Domain.Entities;

// The owner's material as group members' copies get it: rebuilt from the material, a new version only when
// something in it changed. Essays and PDF notes are never part of it
public class MaterialSourceSnapshot
{
    public Guid MaterialId { get; set; }
    public Material Material { get; set; } = null!;

    public int Version { get; set; }

    // SHA-256 of the snapshot, to tell a real change from a rebuild
    [MaxLength(64)]
    public required string Hash { get; set; }

    public required JsonDocument Snapshot { get; set; }
    public required DateTime UpdatedAt { get; set; }
}

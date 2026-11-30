using System.ComponentModel.DataAnnotations;
using Domain.Utility.Essay;

namespace Domain.Entities;

// One mistake marked in a draft, with the smallest fix and why. Offsets are UTF-16 code units into the draft's
// text, the same as string indices in JavaScript
public class EssayCorrection
{
    public const int MaxFragmentLength = 300;
    public const int MaxExplanationLength = 400;

    public Guid Id { get; set; }
    public Guid ReviewId { get; set; }
    public EssayReview Review { get; set; } = null!;
    // Order in the text
    public int Position { get; set; }
    // Null only for a correction copied from an old check that could not be found in the text
    public int? StartOffset { get; set; }
    public int? EndOffset { get; set; }
    [MaxLength(MaxFragmentLength)]
    public required string OriginalText { get; set; }
    [MaxLength(MaxFragmentLength)]
    public required string SuggestedText { get; set; }
    public EssayCorrectionCategory Category { get; set; }
    [MaxLength(64)]
    public string? RuleCode { get; set; }
    [MaxLength(MaxExplanationLength)]
    public required string Explanation { get; set; }
    public EssayCorrectionSeverity Severity { get; set; }
}

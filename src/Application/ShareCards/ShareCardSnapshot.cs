using System.Text.Json;
using System.Text.Json.Serialization;
using Application.DTOs.MaterialHistory;
using Application.MaterialHistory;
using Domain.Utility.Milestone;
using Domain.Utility.Share;

namespace Application.ShareCards;

// What a card shows, frozen at creation. Only what its author turned on is in it: no user id, no email,
// nothing live. Enums are written as names, so these names must never change
public sealed record ShareCardSnapshot
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public required ShareCardTemplate Template { get; init; }
    public required DateTime CreatedAt { get; init; }
    // The author's nickname, only when they chose to show it
    public string? DisplayName { get; init; }
    // For the "join" link under the card
    public required string ReferralCode { get; init; }
    public required bool HideExactNumbers { get; init; }
    public required List<CardMaterial> Materials { get; init; }
    public CardMilestone? Milestone { get; init; }
    // Month and year recaps: the period and what it came to
    public CardRecap? Recap { get; init; }
    // Essay progress: the first and latest score of one essay; no title, no text
    public CardEssay? Essay { get; init; }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

public sealed record CardMaterial
{
    public string? Title { get; init; }
    public WreathDto? Wreath { get; init; }
    // The first day of study on it, for "then"
    public DateOnly? Since { get; init; }
    public required List<CardMetric> Metrics { get; init; }
}

// "Then" is set by templates that compare, for metrics that have a start worth showing
public sealed record CardMetric(HistoryMetric Key, MetricValue Now, MetricValue? Then = null);

public sealed record CardMilestone(MilestoneType Type, int Threshold, DateTime AchievedAt);

public sealed record CardRecap
{
    public required RecapKind Kind { get; init; }
    // "2026-11" or "2026"
    public required string Period { get; init; }
    // Leaves for the milestones reached in the period
    public WreathDto? Wreath { get; init; }
    public required List<CardMetric> Metrics { get; init; }
    public CardWord? MostReviewedWord { get; init; }
    public CardWord? HardestWord { get; init; }
}

public sealed record CardEssay
{
    // Essay language code ("de") and exam code ("Ielts/B2/Essay"), for "German · IELTS B2"
    public required string Language { get; init; }
    public string? Format { get; init; }
    public required int Drafts { get; init; }
    public required MetricValue LatestScore { get; init; }
    public MetricValue? FirstScore { get; init; }
    // The exam's own scale when there is one: an IELTS band ("6.5") or a level ("B1")
    public string? LatestResult { get; init; }
    public string? FirstResult { get; init; }
    public required DateTime ReviewedAt { get; init; }
}

// A word named on a recap, with how often it was answered (and missed, for the hardest one)
public sealed record CardWord(string Term, MetricValue Answers, MetricValue? Misses = null);

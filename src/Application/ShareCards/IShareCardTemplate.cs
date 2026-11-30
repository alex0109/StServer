using Application.DTOs.MaterialHistory;
using Application.Interfaces;
using Application.MaterialHistory;
using Domain.Entities;
using Domain.Utility.Share;

namespace Application.ShareCards;

// One material as a card sees it: its history now and on its first day of study
public sealed record CardSource(Guid MaterialId, string Title, MaterialHistoryDto History, MaterialHistoryDayDto? FirstDay);

// A recap and the titles of the materials it covers
public sealed record RecapInput(MaterialRecap Recap, IReadOnlyList<string> Titles);

// One essay's reviews, oldest first: what an essay progress card compares
public sealed record EssayCardInput(string Language, string? Format, int Drafts, IReadOnlyList<EssayCardReview> Reviews);

public sealed record EssayCardReview(int Score, string? ExamResult, DateTime ReviewedAt);

public sealed record CardInput(
    IReadOnlyList<CardSource> Materials,
    HistoryVisibility Visibility,
    MaterialMilestone? Milestone,
    string? DisplayName,
    string ReferralCode,
    DateTime CreatedAt,
    RecapInput? Recap = null,
    EssayCardInput? Essay = null);

// How one kind of card is built. A new kind is a new class: templates are found by DI
public interface IShareCardTemplate
{
    ShareCardTemplate Template { get; }

    // How many materials the card takes, and whether it needs a milestone
    int MinMaterials { get; }
    int MaxMaterials { get; }
    bool NeedsMilestone { get; }
    // Set for recaps: the card covers a calendar month or year instead of each material's history
    RecapKind? Period { get; }
    // Set for essay cards: the card is about one essay, not materials
    bool NeedsEssay => false;

    ShareCardSnapshot Build(CardInput input);
}

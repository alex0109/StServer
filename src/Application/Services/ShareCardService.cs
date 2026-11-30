using System.Security.Cryptography;
using System.Text.Json;
using Application.DTOs.ShareCard;
using Application.Exceptions;
using Application.Interfaces;
using Application.MaterialHistory;
using Application.ShareCards;
using Domain.Entities;
using Domain.Utility.Share;

namespace Application.Services;

// Creates frozen cards of the author's own materials. The numbers come from the history service, so a card
// shows exactly what the History tab showed at that moment
public class ShareCardService : IShareCardService
{
    // Active cards a user may have at once: plenty for sharing, a stop for a script
    public const int MaxActiveCards = 100;

    private readonly IEnumerable<IShareCardTemplate> _templates;
    private readonly IShareCardRepository _cards;
    private readonly IMaterialRepository _materials;
    private readonly IMaterialHistoryService _history;
    private readonly IMilestoneRepository _milestones;
    private readonly IUserProfileService _profiles;
    private readonly IMaterialRecapService _recaps;
    private readonly IUserContext _user;
    private readonly MaterialHistoryOptions _options;
    private readonly TimeProvider _time;
    private readonly IEssayRepository? _essays;

    public ShareCardService(
        IEnumerable<IShareCardTemplate> templates,
        IShareCardRepository cards,
        IMaterialRepository materials,
        IMaterialHistoryService history,
        IMilestoneRepository milestones,
        IUserProfileService profiles,
        IMaterialRecapService recaps,
        IUserContext user,
        MaterialHistoryOptions options,
        TimeProvider time,
        IEssayRepository? essays = null)
    {
        _essays = essays;
        _templates = templates;
        _cards = cards;
        _materials = materials;
        _history = history;
        _milestones = milestones;
        _profiles = profiles;
        _recaps = recaps;
        _user = user;
        _options = options;
        _time = time;
    }

    public async Task<ShareCardDto?> CreateAsync(ShareCardCreateDto dto)
    {
        var userId = _user.UserId;
        if (await _cards.CountActiveAsync(userId) >= MaxActiveCards)
            throw new LimitExceededException($"At most {MaxActiveCards} cards can be shared at once; revoke an old one first");

        var built = await BuildAsync(dto, await _profiles.GetReferralCodeAsync(userId));
        if (built is null) return null;

        var card = new ShareCard
        {
            Id = Guid.NewGuid(),
            PublicSlug = await NewSlugAsync(),
            UserId = userId,
            Template = dto.Template,
            MaterialIds = built.MaterialIds,
            VisibleMetrics = dto.VisibleMetrics.Distinct().ToList(),
            ShowDisplayName = built.Snapshot.DisplayName is not null,
            HideExactNumbers = dto.HideExactNumbers,
            Snapshot = JsonSerializer.SerializeToDocument(built.Snapshot, ShareCardSnapshot.Json),
            CreatedAt = built.Snapshot.CreatedAt,
        };

        await _cards.AddAsync(card);
        await _cards.SaveChangesAsync();

        return ToDto(card);
    }

    // The snapshot a card would have now, saved nowhere: the live preview of the card editor
    public async Task<JsonDocument?> PreviewAsync(ShareCardCreateDto dto)
    {
        var built = await BuildAsync(dto, PreviewReferralCode);
        return built is null ? null : JsonSerializer.SerializeToDocument(built.Snapshot, ShareCardSnapshot.Json);
    }

    // A preview needs no real code, so looking at one never makes it
    private const string PreviewReferralCode = "PREVIEW0";

    private sealed record BuiltCard(ShareCardSnapshot Snapshot, List<Guid> MaterialIds);

    private async Task<BuiltCard?> BuildAsync(ShareCardCreateDto dto, string referralCode)
    {
        var userId = _user.UserId;
        if (!_options.CardsOnFor(userId)) return null;

        var template = _templates.FirstOrDefault(x => x.Template == dto.Template)
                       ?? throw new BadRequestException("Unknown card template");
        var materialIds = dto.MaterialIds.Distinct().ToList();
        if (materialIds.Count < template.MinMaterials || materialIds.Count > template.MaxMaterials)
            throw new BadRequestException($"This card takes {template.MinMaterials} to {template.MaxMaterials} materials");
        if (dto.VisibleMetrics.Any(x => !Enum.IsDefined(x)))
            throw new BadRequestException("Unknown metric");
        if (template.NeedsMilestone != dto.MilestoneId.HasValue)
            throw new BadRequestException(template.NeedsMilestone ? "This card needs a milestone" : "This card takes no milestone");
        if (template.NeedsEssay != dto.EssayId.HasValue)
            throw new BadRequestException(template.NeedsEssay ? "This card needs an essay" : "This card takes no essay");

        // An essay card: the author's own essay with at least one completed review
        EssayCardInput? essay = null;
        if (dto.EssayId is { } essayId)
        {
            if (_essays is null) return null;
            essay = await _essays.GetEssayCardAsync(essayId, userId);
            if (essay is null) return null;
            if (essay.Reviews.Count == 0) throw new BadRequestException("The essay has no review to share yet");
        }

        // A recap covers a period of the materials, so it needs only to know they are the user's
        RecapInput? recap = null;
        if (template.Period is { } kind)
        {
            var period = RecapPeriod.Parse(kind, dto.Period)
                         ?? throw new BadRequestException(kind == RecapKind.Month ? "Period must be a month like 2026-11" : "Period must be a year like 2026");
            if (period.From > await _recaps.TodayAsync(userId))
                throw new BadRequestException("A recap can't be of a period that hasn't started");

            var titles = new List<string>();
            foreach (var materialId in materialIds)
            {
                var material = await _materials.GetByIdAsync(materialId, userId);
                if (material is null) return null;
                titles.Add(material.Title);
            }

            recap = new RecapInput(await _recaps.BuildAsync(userId, materialIds, period), titles);
        }

        // Only the author's own materials: someone else's is "not found", like a missing one
        var sources = new List<CardSource>();
        foreach (var materialId in recap is null ? materialIds : [])
        {
            var material = await _materials.GetByIdAsync(materialId, userId);
            var history = material is null ? null : await _history.GetAsync(materialId, null, null);
            if (material is null || history is null) return null;

            var firstDay = history.Summary.FirstStudiedOn is { } first
                ? (await _history.GetAsync(materialId, first, first))?.Days.FirstOrDefault()
                : null;
            sources.Add(new CardSource(materialId, material.Title, history, firstDay));
        }

        MaterialMilestone? milestone = null;
        if (dto.MilestoneId is { } milestoneId)
        {
            milestone = (await _milestones.GetAsync(userId, materialIds[0])).FirstOrDefault(x => x.Id == milestoneId);
            if (milestone is null) return null;
        }

        var displayName = dto.ShowDisplayName ? (await _profiles.GetAsync()).Nickname : null;
        var now = _time.GetUtcNow().UtcDateTime;
        var visibility = new HistoryVisibility(dto.VisibleMetrics.ToHashSet(), dto.HideExactNumbers);

        var snapshot = template.Build(new CardInput(sources, visibility, milestone, displayName, referralCode, now, recap, essay));

        return new BuiltCard(snapshot, materialIds);
    }

    public async Task<List<ShareCardDto>?> GetAllAsync()
    {
        if (!_options.CardsOnFor(_user.UserId)) return null;

        return (await _cards.GetAllAsync(_user.UserId)).Select(ToDto).ToList();
    }

    public async Task<bool> RevokeAsync(Guid id)
    {
        var card = await _cards.GetAsync(id, _user.UserId);
        if (card is null) return false;

        card.RevokedAt ??= _time.GetUtcNow().UtcDateTime;
        await _cards.SaveChangesAsync();

        return true;
    }

    public async Task<PublicShareCardDto?> GetPublicAsync(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length != ShareCard.SlugLength) return null;

        var card = await _cards.GetActiveBySlugAsync(slug);

        return card is null
            ? null
            : new PublicShareCardDto { Slug = card.PublicSlug, Template = card.Template, Snapshot = card.Snapshot, CreatedAt = card.CreatedAt };
    }

    // 18 random bytes, url safe base64 without padding: 24 characters, like share links of materials
    private async Task<string> NewSlugAsync()
    {
        while (true)
        {
            var slug = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('+', '-').Replace('/', '_');
            if (!await _cards.SlugExistsAsync(slug)) return slug;
        }
    }

    private static ShareCardDto ToDto(ShareCard card) => new()
    {
        Id = card.Id,
        Slug = card.PublicSlug,
        Template = card.Template,
        MaterialIds = card.MaterialIds,
        VisibleMetrics = card.VisibleMetrics,
        ShowDisplayName = card.ShowDisplayName,
        HideExactNumbers = card.HideExactNumbers,
        Snapshot = card.Snapshot,
        CreatedAt = card.CreatedAt,
        RevokedAt = card.RevokedAt,
    };
}

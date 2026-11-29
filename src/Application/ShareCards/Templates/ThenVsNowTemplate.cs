using Application.MaterialHistory;
using Domain.Utility.Share;

namespace Application.ShareCards.Templates;

// Where each material started and where it is now: mastery and essay score then and now, totals now
public sealed class ThenVsNowTemplate : IShareCardTemplate
{
    public ShareCardTemplate Template => ShareCardTemplate.ThenVsNow;
    public int MinMaterials => 1;
    public int MaxMaterials => 4;
    public RecapKind? Period => null;
    public bool NeedsMilestone => false;

    public ShareCardSnapshot Build(CardInput input) => new()
    {
        Template = Template,
        CreatedAt = input.CreatedAt,
        DisplayName = input.DisplayName,
        ReferralCode = input.ReferralCode,
        HideExactNumbers = input.Visibility.HideExactNumbers,
        Materials = input.Materials.Select(x => CardMetrics.Material(x, input.Visibility, withThen: true)).ToList(),
    };
}

using Application.MaterialHistory;
using Domain.Utility.Share;

namespace Application.ShareCards.Templates;

// One milestone of one material, with what the author chose to show of the material now
public sealed class MilestoneTemplate : IShareCardTemplate
{
    public ShareCardTemplate Template => ShareCardTemplate.Milestone;
    public int MinMaterials => 1;
    public int MaxMaterials => 1;
    public RecapKind? Period => null;
    public bool NeedsMilestone => true;

    public ShareCardSnapshot Build(CardInput input)
    {
        var milestone = input.Milestone ?? throw new InvalidOperationException("A milestone card needs its milestone");

        return new ShareCardSnapshot
        {
            Template = Template,
            CreatedAt = input.CreatedAt,
            DisplayName = input.DisplayName,
            ReferralCode = input.ReferralCode,
            HideExactNumbers = input.Visibility.HideExactNumbers,
            Materials = input.Materials.Select(x => CardMetrics.Material(x, input.Visibility, withThen: false)).ToList(),
            Milestone = new CardMilestone(milestone.Type, milestone.Threshold, milestone.AchievedAt),
        };
    }
}

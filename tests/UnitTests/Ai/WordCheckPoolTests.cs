using Application.Admin;
using Application.Ai;
using Application.Ai.Pricing;
using Application.Billing;
using Application.Exceptions;
using Application.Interfaces;
using Application.Services.Ai;
using Domain.Entities;
using Domain.Utility.Ai;
using Domain.Utility.Subscription;
using Moq;
using Shouldly;

namespace UnitTests.Ai;

// Word checks take their units from the word explanations' monthly quota; credits stay their own
public class WordCheckPoolTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MonthStart = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly Guid _userId = Guid.NewGuid();
    private readonly FakeAiUsageRepository _usage = new();
    private readonly FakeCreditRepository _credits = new();
    private readonly Mock<ISubscriptionTierProvider> _plans = new();
    private readonly Mock<TimeProvider> _time = new();
    private readonly AiUsageService _sut;

    public WordCheckPoolTests()
    {
        _plans.Setup(x => x.GetAiPlanAsync(_userId)).ReturnsAsync(new AiPlanPeriod(SubscriptionTier.Free, MonthStart, MonthStart.AddMonths(1)));
        _time.Setup(x => x.GetUtcNow()).Returns(new DateTimeOffset(Now));
        _sut = new AiUsageService(_usage, _credits, new FakeLimitLock(), _plans.Object, TestPricing.Shipped(),
            new AiPricingOptions(), new AiOptions(), _time.Object, Mock.Of<IAiCreditConsent>());
    }

    private void Used(AiFeature feature, int units) => _usage.Usages.Add(new AiUsage
    {
        Id = Guid.NewGuid(), UserId = _userId, Feature = feature, Units = units, Source = AiUsageSource.Quota,
        Status = AiUsageStatus.Succeeded, CreatedAt = Now.AddDays(-1),
    });

    [Fact]
    public void TheShippedConfig_PoolsChecksWithExplanations()
    {
        var pricing = TestPricing.Shipped();

        pricing.PoolOf(AiFeature.WordCheck).ShouldBe(AiFeature.WordExplanation);
        pricing.PoolMembers(AiFeature.WordExplanation).ShouldBe([AiFeature.WordExplanation, AiFeature.WordCheck, AiFeature.SentenceDrill], ignoreOrder: true);
        pricing.QuotaOf(SubscriptionTier.Free, AiFeature.WordCheck).ShouldBe(100);
        pricing.QuotaOf(SubscriptionTier.Plus, AiFeature.WordCheck).ShouldBe(300);
        // A check is cheaper than an explanation, so the pool's worst case holds
        pricing.BlendedCost(AiFeature.WordCheck).ShouldBeLessThan(pricing.BlendedCost(AiFeature.WordExplanation));
    }

    [Fact]
    public async Task ChecksAndExplanations_ShareTheQuota()
    {
        Used(AiFeature.WordExplanation, 60);
        Used(AiFeature.WordCheck, 39);

        (await _sut.ReserveAsync(_userId, AiFeature.WordCheck)).Source.ShouldBe(AiUsageSource.Quota);
        (await _sut.CanUseAsync(_userId, AiFeature.WordExplanation)).ShouldBeFalse();
        var denied = await Should.ThrowAsync<AiUsageDeniedException>(() => _sut.ReserveAsync(_userId, AiFeature.WordExplanation));
        denied.Code.ShouldBe(AiDenialCode.QuotaExhausted);

        var usage = await _sut.GetUsageAsync(_userId);
        usage.Features.Single(x => x.Feature == AiFeature.WordExplanation).Used.ShouldBe(100);
        var checks = usage.Features.Single(x => x.Feature == AiFeature.WordCheck);
        checks.Used.ShouldBe(100);
        checks.QuotaPool.ShouldBe(AiFeature.WordExplanation);
    }

    [Fact]
    public async Task OverThePool_StudyCreditsPayFiveChecksAPiece_OnlyWithAutoUse()
    {
        Used(AiFeature.WordExplanation, 100);
        _credits.Give(_userId, 3);

        (await _sut.CanUseAsync(_userId, AiFeature.WordCheck)).ShouldBeFalse();

        _credits.Wallets.Single(x => x.UserId == _userId).AutoUseForStudy = true;
        (await _sut.CanUseAsync(_userId, AiFeature.WordCheck)).ShouldBeTrue();
        for (var i = 0; i < 5; i++)
            (await _sut.ReserveAsync(_userId, AiFeature.WordCheck)).Source.ShouldBe(AiUsageSource.Credits);

        // Five checks in one started block: one credit
        _credits.Balance(_userId).ShouldBe(2);
    }

    [Fact]
    public void APoolMember_CostingMoreThanItsPool_Fails()
    {
        var pricing = TestPricing.Shipped();
        pricing.Features[AiFeature.WordCheck].UnitCost = 0.01m;

        PricingValidator.Validate(pricing).ShouldContain(x => x.StartsWith("WordCheck: costs more"));
    }

    [Fact]
    public void APoolMember_WithAQuotaOfItsOwn_Fails()
    {
        var pricing = TestPricing.Shipped();
        pricing.Plans[SubscriptionTier.Plus].Quotas[AiFeature.WordCheck] = 50;

        PricingValidator.Validate(pricing).ShouldContain(x => x.StartsWith("WordCheck: shares"));
    }
}

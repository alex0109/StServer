using System.Net;
using System.Security.Cryptography;
using System.Text;
using Application.Billing;
using Application.Exceptions;
using Domain.Utility.Subscription;
using Infrastructure.Billing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;

namespace UnitTests.Billing;

public class StripeBillingProviderTests
{
    private const string Secret = "whsec_test_only";
    private static readonly DateTime Now = new(2026, 10, 31, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid UserId = Guid.Parse("8c6f3d2a-1b4e-4f5a-9c7d-0e1f2a3b4c5d");

    private readonly FakeStripeHandler _handler = new();
    private readonly Mock<IHttpClientFactory> _factory = new();

    public StripeBillingProviderTests()
    {
        _factory.Setup(x => x.CreateClient(StripeApi.HttpClientName))
            .Returns(() => new HttpClient(_handler, disposeHandler: false) { BaseAddress = new Uri("https://api.stripe.com/") });
    }

    private static StripeSettings Settings(StripeTaxMode tax = StripeTaxMode.None, int trialDays = 0) => new(
        "sk_test_key",
        Secret,
        new Dictionary<(BillingPlan, BillingInterval), string>
        {
            [(BillingPlan.Plus, BillingInterval.Month)] = "price_plus_month",
            [(BillingPlan.Plus, BillingInterval.Year)] = "price_plus_year",
            [(BillingPlan.Duo, BillingInterval.Month)] = "price_duo_month",
        },
        new Dictionary<string, string> { ["small"] = "price_credits_small", ["medium"] = "price_credits_medium" },
        tax,
        trialDays,
        new Uri("https://www.studytracker.xyz/"));

    private StripeBillingProvider Provider(StripeSettings? settings = null)
    {
        settings ??= Settings();
        return new StripeBillingProvider(
            new StripeApi(_factory.Object, settings, NullLogger<StripeApi>.Instance),
            new MemoryCache(new MemoryCacheOptions()),
            settings,
            NullLogger<StripeBillingProvider>.Instance);
    }

    private static string Signature(string secret, long timestamp, byte[] body)
    {
        byte[] payload = [.. Encoding.ASCII.GetBytes($"{timestamp}."), .. body];
        return Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload)).ToLowerInvariant();
    }

    private static long Unix(DateTime time) => new DateTimeOffset(time).ToUnixTimeSeconds();

    private static byte[] SubscriptionEvent(
        string type = "customer.subscription.updated",
        string status = "active",
        string price = "price_plus_month",
        bool cancelAtPeriodEnd = false,
        DateTime? cancelAt = null) =>
        Encoding.UTF8.GetBytes($$"""
        {
          "id": "evt_1",
          "object": "event",
          "type": "{{type}}",
          "created": {{Unix(Now)}},
          "data": {
            "object": {
              "id": "sub_1",
              "object": "subscription",
              "customer": "cus_1",
              "status": "{{status}}",
              "cancel_at_period_end": {{(cancelAtPeriodEnd ? "true" : "false")}},
              "cancel_at": {{(cancelAt is { } at ? Unix(at).ToString() : "null")}},
              "trial_end": null,
              "metadata": { "user_id": "{{UserId}}" },
              "items": {
                "object": "list",
                "data": [
                  {
                    "id": "si_1",
                    "current_period_start": {{Unix(Now.AddDays(-1))}},
                    "current_period_end": {{Unix(Now.AddDays(29))}},
                    "price": { "id": "{{price}}", "recurring": { "interval": "month" } }
                  }
                ]
              }
            }
          }
        }
        """);

    [Fact]
    public void Webhook_SignedByStripe_IsAcceptedForFiveMinutes()
    {
        var body = SubscriptionEvent();
        var signedAt = Unix(Now);
        var header = $"t={signedAt},v1={Signature(Secret, signedAt, body)},v0=ignored";
        var provider = Provider();

        provider.VerifyWebhook(header, body, Now.AddMinutes(4)).ShouldBeTrue();
        // A captured delivery can't be replayed later
        provider.VerifyWebhook(header, body, Now.AddMinutes(6)).ShouldBeFalse();
        // Signed for another body
        provider.VerifyWebhook(header, [.. body, (byte)' '], Now).ShouldBeFalse();
    }

    [Fact]
    public void Webhook_WhileTheSecretRolls_EitherSignatureCounts()
    {
        var body = SubscriptionEvent();
        var signedAt = Unix(Now);
        var header = $"t={signedAt},v1={Signature("whsec_old", signedAt, body)},v1={Signature(Secret, signedAt, body)}";

        Provider().VerifyWebhook(header, body, Now).ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1=abc")]
    [InlineData("t=notanumber,v1=abc")]
    [InlineData("t=1793448000")]
    public void Webhook_WithoutAProperSignature_IsRefused(string? header)
    {
        Provider().VerifyWebhook(header, SubscriptionEvent(), Now).ShouldBeFalse();
    }

    [Fact]
    public void SubscriptionEvent_IsReadInTheAppsWords()
    {
        var parsed = Provider().ParseEvent(SubscriptionEvent(type: "customer.subscription.created")).ShouldNotBeNull();

        parsed.EventId.ShouldBe("evt_1");
        parsed.Type.ShouldBe("customer.subscription.created");
        parsed.OccurredAt.ShouldBe(Now);
        parsed.UserId.ShouldBe(UserId);
        parsed.CustomerId.ShouldBe("cus_1");
        parsed.SubscriptionId.ShouldBe("sub_1");
        parsed.Tier.ShouldBe(SubscriptionTier.Plus);
        parsed.Status.ShouldBe(SubscriptionStatus.Active);
        // Since API 2025-03-31 the period comes from the subscription item
        parsed.PeriodStart.ShouldBe(Now.AddDays(-1));
        parsed.PeriodEnd.ShouldBe(Now.AddDays(29));
        parsed.CancelAtPeriodEnd.ShouldBeFalse();
    }

    [Theory]
    [InlineData("trialing", SubscriptionStatus.Trialing)]
    [InlineData("past_due", SubscriptionStatus.PastDue)]
    // The first payment isn't through yet: nothing is given before it is
    [InlineData("incomplete", SubscriptionStatus.Expired)]
    [InlineData("incomplete_expired", SubscriptionStatus.Expired)]
    [InlineData("unpaid", SubscriptionStatus.Expired)]
    [InlineData("paused", SubscriptionStatus.Expired)]
    [InlineData("canceled", SubscriptionStatus.Expired)]
    public void Statuses_GiveAccessOnlyWhilePaidFor(string status, SubscriptionStatus expected)
    {
        Provider().ParseEvent(SubscriptionEvent(status: status))!.Status.ShouldBe(expected);
    }

    [Fact]
    public void CancellingAtTheEnd_OrOnADate_MeansItWontRenew()
    {
        var provider = Provider();

        provider.ParseEvent(SubscriptionEvent(cancelAtPeriodEnd: true))!.CancelAtPeriodEnd.ShouldBeTrue();
        provider.ParseEvent(SubscriptionEvent(cancelAt: Now.AddDays(29)))!.CancelAtPeriodEnd.ShouldBeTrue();
        // Still paid for until then
        provider.ParseEvent(SubscriptionEvent(cancelAt: Now.AddDays(29)))!.Status.ShouldBe(SubscriptionStatus.Active);
        provider.ParseEvent(SubscriptionEvent(price: "price_duo_month"))!.Tier.ShouldBe(SubscriptionTier.Duo);
    }

    [Fact]
    public void OtherEvents_AndUnknownPrices()
    {
        var provider = Provider();

        provider.ParseEvent("""{"id":"evt_2","type":"checkout.session.completed","created":1,"data":{"object":{"object":"checkout.session"}}}"""u8.ToArray())
            .ShouldBeNull();
        provider.ParseEvent("not json"u8.ToArray()).ShouldBeNull();

        // A price made by hand in the dashboard gives no tier on its own
        provider.ParseEvent(SubscriptionEvent(price: "price_someone_else"))!.Tier.ShouldBeNull();
    }

    [Fact]
    public async Task Checkout_CarriesTheUserIdTheServerKnows()
    {
        _handler.Answers.Enqueue("""{"url":"https://checkout.stripe.com/c/pay/cs_test_1"}""");

        var url = await Provider(Settings(trialDays: 7)).CreateCheckoutUrlAsync(
            new BillingCheckout(UserId, "reader@example.com", BillingPlan.Plus, BillingInterval.Year, null, "nb"),
            TestContext.Current.CancellationToken);

        url.ShouldBe("https://checkout.stripe.com/c/pay/cs_test_1");
        var request = _handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.ShouldBe("/v1/checkout/sessions");
        request.Headers.Authorization!.Parameter.ShouldBe("sk_test_key");
        request.Headers.GetValues("Stripe-Version").ShouldHaveSingleItem().ShouldBe(StripeApi.ApiVersion);

        var form = _handler.Forms.Single();
        form["mode"].ShouldBe("subscription");
        form["line_items[0][price]"].ShouldBe("price_plus_year");
        form["client_reference_id"].ShouldBe(UserId.ToString());
        form["subscription_data[metadata][user_id]"].ShouldBe(UserId.ToString());
        form["success_url"].ShouldBe("https://www.studytracker.xyz/limits?checkout=success");
        form["cancel_url"].ShouldBe("https://www.studytracker.xyz/limits?checkout=cancelled");
        form["customer_email"].ShouldBe("reader@example.com");
        form["locale"].ShouldBe("nb");
        // First plan: the trial is offered
        form["subscription_data[trial_period_days]"].ShouldBe("7");
        form.ShouldNotContainKey("automatic_tax[enabled]");
        form.ShouldNotContainKey("managed_payments[enabled]");
    }

    [Fact]
    public async Task Checkout_ForAFormerCustomer_ReusesIt_WithoutATrial()
    {
        _handler.Answers.Enqueue("""{"url":"https://checkout.stripe.com/c/pay/cs_test_2"}""");

        await Provider(Settings(StripeTaxMode.Automatic, trialDays: 7)).CreateCheckoutUrlAsync(
            new BillingCheckout(UserId, "reader@example.com", BillingPlan.Duo, BillingInterval.Month, "cus_1", "uk"),
            TestContext.Current.CancellationToken);

        var form = _handler.Forms.Single();
        form["customer"].ShouldBe("cus_1");
        form.ShouldNotContainKey("customer_email");
        form.ShouldNotContainKey("subscription_data[trial_period_days]");
        form["locale"].ShouldBe("auto");
        form["automatic_tax[enabled]"].ShouldBe("true");
        form["billing_address_collection"].ShouldBe("required");
        form["customer_update[address]"].ShouldBe("auto");
    }

    [Fact]
    public async Task Checkout_WithManagedPayments_LeavesTaxToStripe()
    {
        _handler.Answers.Enqueue("""{"url":"https://checkout.stripe.com/c/pay/cs_test_3"}""");

        await Provider(Settings(StripeTaxMode.Managed)).CreateCheckoutUrlAsync(
            new BillingCheckout(UserId, null, BillingPlan.Plus, BillingInterval.Month, null, "en-GB"),
            TestContext.Current.CancellationToken);

        var form = _handler.Forms.Single();
        form["managed_payments[enabled]"].ShouldBe("true");
        form.ShouldNotContainKey("automatic_tax[enabled]");
        form.ShouldNotContainKey("tax_id_collection[enabled]");
        form.ShouldNotContainKey("customer_email");
    }

    [Fact]
    public async Task Checkout_ForAPlanWithoutAPrice_IsUnavailable()
    {
        await Should.ThrowAsync<BillingUnavailableException>(() => Provider().CreateCheckoutUrlAsync(
            new BillingCheckout(UserId, null, BillingPlan.Duo, BillingInterval.Year, null, null),
            TestContext.Current.CancellationToken));

        _handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task StripeErrors_BecomeUnavailable()
    {
        _handler.Statuses.Enqueue(HttpStatusCode.BadRequest);
        _handler.Answers.Enqueue("""{"error":{"code":"resource_missing","message":"No such price"}}""");

        await Should.ThrowAsync<BillingUnavailableException>(() => Provider().CreateCheckoutUrlAsync(
            new BillingCheckout(UserId, null, BillingPlan.Plus, BillingInterval.Month, null, null),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Portal_ReturnsToTheLimitsPage()
    {
        _handler.Answers.Enqueue("""{"url":"https://billing.stripe.com/p/session/test_1"}""");

        (await Provider().CreatePortalUrlAsync("cus_1", "uk", cancellationToken: TestContext.Current.CancellationToken)).ShouldBe("https://billing.stripe.com/p/session/test_1");

        _handler.Requests.Single().RequestUri!.AbsolutePath.ShouldBe("/v1/billing_portal/sessions");
        var form = _handler.Forms.Single();
        form["customer"].ShouldBe("cus_1");
        form["return_url"].ShouldBe("https://www.studytracker.xyz/limits");
    }

    [Fact]
    public async Task Portal_ChangePlan_OpensOnSwitchingPlans()
    {
        _handler.Answers.Enqueue("""{"url":"https://billing.stripe.com/p/session/switch"}""");

        (await Provider().CreatePortalUrlAsync("cus_1", "uk", "sub_1", TestContext.Current.CancellationToken))
            .ShouldBe("https://billing.stripe.com/p/session/switch");

        var form = _handler.Forms.Single();
        form["flow_data[type]"].ShouldBe("subscription_update");
        form["flow_data[subscription_update][subscription]"].ShouldBe("sub_1");
        form["flow_data[after_completion][redirect][return_url]"].ShouldBe("https://www.studytracker.xyz/limits");
    }

    [Fact]
    public async Task Portal_ChangePlan_WhenSwitchingIsOff_OpensTheUsualPortal()
    {
        _handler.Statuses.Enqueue(HttpStatusCode.BadRequest);
        _handler.Answers.Enqueue("""{"error":{"message":"The subscription update feature in the portal configuration is disabled."}}""");
        _handler.Answers.Enqueue("""{"url":"https://billing.stripe.com/p/session/usual"}""");

        (await Provider().CreatePortalUrlAsync("cus_1", "uk", "sub_1", TestContext.Current.CancellationToken))
            .ShouldBe("https://billing.stripe.com/p/session/usual");

        _handler.Forms.Count.ShouldBe(2);
        _handler.Forms[1].ContainsKey("flow_data[type]").ShouldBeFalse();
    }

    private static byte[] CheckoutEvent(string mode, string paymentStatus, string kind = "ai_credits") => Encoding.UTF8.GetBytes($$$"""
        {"id":"evt_c1","type":"checkout.session.completed","created":{{{Unix(Now)}}},
         "data":{"object":{"id":"cs_1","object":"checkout.session","mode":"{{{mode}}}","payment_status":"{{{paymentStatus}}}",
           "payment_intent":"pi_1","amount_total":500,"metadata":{"kind":"{{{kind}}}","user_id":"{{{UserId}}}","pack_id":"medium"} } } }
        """);

    [Fact]
    public void APaidCreditCheckout_IsAPurchase_OthersAreNot()
    {
        var purchase = Provider().ParseCreditEvent(CheckoutEvent("payment", "paid")).ShouldNotBeNull();

        purchase.Kind.ShouldBe(CreditEventKind.Purchase);
        purchase.UserId.ShouldBe(UserId);
        purchase.PackId.ShouldBe("medium");
        purchase.SessionId.ShouldBe("cs_1");
        purchase.Reference.ShouldBe("pi_1");

        Provider().ParseCreditEvent(CheckoutEvent("payment", "unpaid")).ShouldBeNull();
        Provider().ParseCreditEvent(CheckoutEvent("subscription", "paid")).ShouldBeNull();
        Provider().ParseCreditEvent(CheckoutEvent("payment", "paid", kind: "other")).ShouldBeNull();
        // A subscription event is no credit event, and the other way round
        Provider().ParseEvent(CheckoutEvent("payment", "paid")).ShouldBeNull();
    }

    [Fact]
    public void ARefundedCharge_CarriesItsPaymentAndAmounts()
    {
        var body = Encoding.UTF8.GetBytes($$"""
            {"id":"evt_r1","type":"charge.refunded","created":{{Unix(Now)}},
             "data":{"object":{"id":"ch_1","object":"charge","payment_intent":"pi_1","amount":500,"amount_refunded":250} } }
            """);

        var refund = Provider().ParseCreditEvent(body).ShouldNotBeNull();

        refund.Kind.ShouldBe(CreditEventKind.Refund);
        refund.Reference.ShouldBe("pi_1");
        refund.Amount.ShouldBe(500);
        refund.AmountRefunded.ShouldBe(250);
    }

    [Fact]
    public void AChargeback_IsARefundOfTheWholeDisputedPayment()
    {
        var body = Encoding.UTF8.GetBytes($$"""
            {"id":"evt_d1","type":"charge.dispute.created","created":{{Unix(Now)}},
             "data":{"object":{"id":"dp_1","object":"dispute","charge":"ch_1","payment_intent":"pi_1","amount":500,"status":"needs_response"} } }
            """);

        var dispute = Provider().ParseCreditEvent(body).ShouldNotBeNull();

        dispute.Kind.ShouldBe(CreditEventKind.Refund);
        dispute.Type.ShouldBe(BillingEventTypes.ChargeDisputeCreated);
        dispute.Reference.ShouldBe("pi_1");
        dispute.AmountRefunded.ShouldBe(dispute.Amount);
    }

    [Fact]
    public async Task CreditCheckout_SellsTheCatalogPrice_AndMakesNothing()
    {
        _handler.Answers.Enqueue("""{"url":"https://checkout.stripe.com/c/pay/cs_1"}""");

        (await Provider().CreateCreditCheckoutUrlAsync(
                new CreditCheckout(UserId, "ann@example.com", "medium", null, "uk"), TestContext.Current.CancellationToken))
            .ShouldBe("https://checkout.stripe.com/c/pay/cs_1");

        var form = _handler.Forms.Single();
        form["mode"].ShouldBe("payment");
        form["line_items[0][price]"].ShouldBe("price_credits_medium");
        form["line_items[0][quantity]"].ShouldBe("1");
        // No price, product, amount or tax code of the app's own: only what the catalog has
        form.Keys.ShouldNotContain(key => key.Contains("price_data") || key.Contains("product_data"));
        form["metadata[user_id]"].ShouldBe(UserId.ToString());
        form["metadata[pack_id]"].ShouldBe("medium");
        form["metadata[kind]"].ShouldBe("ai_credits");
        form["success_url"].ShouldBe("https://www.studytracker.xyz/limits?credits=success");
    }

    [Fact]
    public async Task CreditCheckout_WithManagedPayments_LeavesTaxToTheCatalog()
    {
        _handler.Answers.Enqueue("""{"url":"https://checkout.stripe.com/c/pay/cs_2"}""");

        await Provider(Settings(StripeTaxMode.Managed)).CreateCreditCheckoutUrlAsync(
            new CreditCheckout(UserId, "ann@example.com", "small", null, "uk"), TestContext.Current.CancellationToken);

        var form = _handler.Forms.Single();
        form["managed_payments[enabled]"].ShouldBe("true");
        form["line_items[0][price]"].ShouldBe("price_credits_small");
        form.Keys.ShouldNotContain(key => key.Contains("tax_behavior") || key.Contains("tax_code"));
    }

    [Fact]
    public async Task CreditCheckout_ForAPackWithoutACatalogPrice_IsUnavailable()
    {
        await Should.ThrowAsync<BillingUnavailableException>(() => Provider().CreateCreditCheckoutUrlAsync(
            new CreditCheckout(UserId, null, "large", null, "uk"), TestContext.Current.CancellationToken));

        _handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task CreditPrices_AreReadOnce_AndWrongOnesSkipped()
    {
        _handler.Respond = path => path switch
        {
            "/v1/prices/price_credits_small" => """{"id":"price_credits_small","active":true,"type":"one_time","currency":"usd","unit_amount":300,"tax_behavior":"inclusive","product":{"id":"prod_1","active":true,"tax_code":"txcd_10103000"}}""",
            // A subscription price would sell a plan, not a pack
            "/v1/prices/price_credits_medium" => """{"id":"price_credits_medium","active":true,"type":"recurring","currency":"usd","unit_amount":500,"product":{"id":"prod_1","active":true}}""",
            _ => "{}",
        };
        var provider = Provider();

        var prices = await provider.GetCreditPricesAsync(TestContext.Current.CancellationToken);

        prices.ShouldHaveSingleItem().ShouldBe(new CreditPackPrice("small", 300, "usd"));
        (await provider.GetCreditPricesAsync(TestContext.Current.CancellationToken)).ShouldBeSameAs(prices);
        _handler.Requests.Count.ShouldBe(2);
        _handler.Requests.ShouldAllBe(x => x.Method == HttpMethod.Get);
    }

    [Fact]
    public async Task CreditPrices_WithManagedPayments_NeedATaxCodeOnTheProduct()
    {
        _handler.Respond = path => path switch
        {
            "/v1/prices/price_credits_small" => """{"id":"price_credits_small","active":true,"type":"one_time","currency":"usd","unit_amount":300,"tax_behavior":"inclusive","product":{"id":"prod_1","active":true,"tax_code":null}}""",
            "/v1/prices/price_credits_medium" => """{"id":"price_credits_medium","active":true,"type":"one_time","currency":"usd","unit_amount":500,"tax_behavior":"inclusive","product":{"id":"prod_2","active":false,"tax_code":"txcd_10103000"}}""",
            _ => "{}",
        };

        (await Provider(Settings(StripeTaxMode.Managed)).GetCreditPricesAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task DeleteCustomer_ThatIsGoneAlready_IsFine()
    {
        _handler.Statuses.Enqueue(HttpStatusCode.NotFound);
        _handler.Answers.Enqueue("""{"error":{"code":"resource_missing"}}""");

        await Provider().DeleteCustomerAsync("cus_1", TestContext.Current.CancellationToken);

        var request = _handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Delete);
        request.RequestUri!.AbsolutePath.ShouldBe("/v1/customers/cus_1");

        // Anything else is retried by the job
        _handler.Statuses.Enqueue(HttpStatusCode.InternalServerError);
        await Should.ThrowAsync<BillingUnavailableException>(() => Provider().DeleteCustomerAsync("cus_1", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Prices_AreReadOnce_AndWrongOnesSkipped()
    {
        _handler.Respond = path => path switch
        {
            "/v1/prices/price_plus_month" => """{"id":"price_plus_month","active":true,"currency":"nok","unit_amount":9900,"recurring":{"interval":"month"}}""",
            // Configured as yearly, but it is a monthly price
            "/v1/prices/price_plus_year" => """{"id":"price_plus_year","active":true,"currency":"nok","unit_amount":99000,"recurring":{"interval":"month"}}""",
            "/v1/prices/price_duo_month" => """{"id":"price_duo_month","active":false,"currency":"nok","unit_amount":19900,"recurring":{"interval":"month"}}""",
            _ => "{}",
        };
        var provider = Provider();

        var prices = await provider.GetPricesAsync(TestContext.Current.CancellationToken);

        var price = prices.ShouldHaveSingleItem();
        (price.Plan, price.Interval, price.Amount, price.Currency).ShouldBe((BillingPlan.Plus, BillingInterval.Month, 9900L, "nok"));
        (await provider.GetPricesAsync(TestContext.Current.CancellationToken)).ShouldBeSameAs(prices);
        _handler.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Prices_BringTheirOtherCurrencies()
    {
        _handler.Respond = path => path == "/v1/prices/price_plus_month"
            ? """{"id":"price_plus_month","active":true,"currency":"nok","unit_amount":7000,"tax_behavior":"inclusive","recurring":{"interval":"month"},"currency_options":{"nok":{"unit_amount":7000},"usd":{"unit_amount":700},"eur":{"tiers_mode":"graduated"}}}"""
            : "{}";

        var prices = await Provider().GetPricesAsync(TestContext.Current.CancellationToken);

        prices.ShouldHaveSingleItem().CurrencyAmounts.ShouldBe(new Dictionary<string, long> { ["nok"] = 7000, ["usd"] = 700 });
        _handler.Requests.ShouldAllBe(x => x.RequestUri!.Query.Contains("currency_options"));
    }

    [Fact]
    public void WithoutKeys_ItIsOff()
    {
        Provider(Settings() with { SecretKey = null }).IsConfigured.ShouldBeFalse();
        Provider(Settings() with { WebhookSecret = null }).IsConfigured.ShouldBeFalse();
        Provider(Settings() with { SiteUrl = null }).IsConfigured.ShouldBeFalse();
        Provider(Settings() with { Prices = new Dictionary<(BillingPlan, BillingInterval), string>() }).IsConfigured.ShouldBeFalse();
        Provider().IsConfigured.ShouldBeTrue();
    }
}

[Collection("Environment")]
public class StripeSettingsTests : IDisposable
{
    private static readonly string[] Variables =
    [
        "STRIPE_SECRET_KEY", "STRIPE_WEBHOOK_SECRET", "STRIPE_TAX_MODE", "STRIPE_TRIAL_DAYS",
        "STRIPE_PRICE_PLUS_MONTHLY", "STRIPE_PRICE_PLUS_YEARLY", "STRIPE_PRICE_DUO_MONTHLY", "STRIPE_PRICE_DUO_YEARLY",
    ];

    public StripeSettingsTests() => Dispose();

    public void Dispose()
    {
        foreach (var name in Variables) Environment.SetEnvironmentVariable(name, null);
    }

    [Fact]
    public void NothingSet_IsOff()
    {
        StripeSettings.FromEnvironment("https://www.studytracker.xyz").IsComplete.ShouldBeFalse();
    }

    [Fact]
    public void ReadsKeysPricesAndOptions()
    {
        Environment.SetEnvironmentVariable("STRIPE_SECRET_KEY", "rk_live_restricted");
        Environment.SetEnvironmentVariable("STRIPE_WEBHOOK_SECRET", "whsec_abc");
        Environment.SetEnvironmentVariable("STRIPE_PRICE_PLUS_MONTHLY", "price_1");
        // Not a price id: ignored
        Environment.SetEnvironmentVariable("STRIPE_PRICE_DUO_MONTHLY", "prod_1");
        Environment.SetEnvironmentVariable("STRIPE_TAX_MODE", "Managed");
        Environment.SetEnvironmentVariable("STRIPE_TRIAL_DAYS", "400");

        var settings = StripeSettings.FromEnvironment("https://www.studytracker.xyz");

        settings.IsComplete.ShouldBeTrue();
        settings.SecretKey.ShouldBe("rk_live_restricted");
        settings.Prices.ShouldHaveSingleItem().Value.ShouldBe("price_1");
        settings.TaxMode.ShouldBe(StripeTaxMode.Managed);
        settings.TrialDays.ShouldBe(90);
        settings.SiteUrl.ShouldBe(new Uri("https://www.studytracker.xyz/"));
    }

    [Fact]
    public void ASiteWithoutHttps_IsRefused_ExceptOnThisMachine()
    {
        StripeSettings.FromEnvironment("http://studytracker.xyz").SiteUrl.ShouldBeNull();
        StripeSettings.FromEnvironment("http://localhost:3000").SiteUrl.ShouldBe(new Uri("http://localhost:3000/"));
    }
}

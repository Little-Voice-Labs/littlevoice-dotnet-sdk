using Xunit;

namespace LittleVoice.Tests;

public class BillingTests
{
    private const string Pricing = """
    {"currency":"usd","price_book_version":2,"free_minutes":30,"free_minutes_need_card":false,
     "billing":{"unit":"second","minimum_seconds":1,"round_up_to_seconds":1},
     "packs":[
       {"code":"starter","name":"Starter","minutes":200,"price_cents":1000,"price_usd":"10.00","rate_cents_per_minute":"5","rate_usd_per_minute":"0.05"},
       {"code":"scale","name":"Scale","minutes":25000,"price_cents":112500,"price_usd":"1125.00","rate_cents_per_minute":"4.5","rate_usd_per_minute":"0.045"}
     ],
     "expiry":{"months":12,"applies_to_free_minutes":true}}
    """;

    private static readonly string Offers = $$"""
    {"offers":[
       {"id":"6f1c2a9e-1111-4c1e-9a3b-0d2f4c5e6a7b","name":"District plan","minutes":50000,"rate_usd_per_minute":"0.035","price_usd":"1750.00","last_buy_on":"2027-01-31"},
       {"id":"7a2d3b0f-2222-4c1e-9a3b-0d2f4c5e6a7b","name":"Open-ended","minutes":1000,"rate_usd_per_minute":"0.04","price_usd":"40.00","last_buy_on":null}
     ],
     "usage": {{Bodies.Usage("120.5")}}}
    """;

    private static readonly string Purchases = $$"""
    {"purchases":[
       {"checkout_id":"aaaaaaaa-0000-4000-8000-000000000001","pack_code":"starter","offer_id":null,"name":"Starter","minutes":200,
        "price_usd":"10.00","status":"paid","created_at":"2026-12-20T10:15:00.123456+00:00","paid_at":"2026-12-20T10:16:02+00:00"},
       {"checkout_id":"aaaaaaaa-0000-4000-8000-000000000002","pack_code":null,"offer_id":"6f1c2a9e-1111-4c1e-9a3b-0d2f4c5e6a7b",
        "name":"District plan","minutes":50000,"price_usd":"1750.00","status":"payment_pending","created_at":"2026-12-19T09:00:00+00:00","paid_at":null}
     ],
     "usage": {{Bodies.Usage("120.5")}}}
    """;

    private static string Checkout(bool withUsage) => $$"""
    {"checkout_id":"bbbbbbbb-0000-4000-8000-000000000003","checkout_url":"https://checkout.stripe.com/c/pay/cs_test_123",
     "purchase":{"pack_code":"starter","offer_id":null,"name":"Starter","minutes":200,"price_usd":"10.00","price_book_version":2}
     {{(withUsage ? ", \"usage\": " + Bodies.Usage("120.5") : "")}}}
    """;

    private static void AssertHeaders(CapturedRequest req, bool keyed = true)
    {
        Assert.Equal("littlevoice-dotnet/0.1.0", string.Join(" ", req.Headers.GetValues("User-Agent")));
        Assert.Contains(req.Headers.Accept, a => a.MediaType == "application/json");
        if (keyed)
        {
            Assert.Equal("Bearer", req.Headers.Authorization!.Scheme);
            Assert.Equal("lv_test_key", req.Headers.Authorization.Parameter);
        }
    }

    // ---- pricing ----

    [Fact]
    public async Task PricingGetsAndParsesEveryField()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Pricing);

        var p = await t.Client.PricingAsync();

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("http://lv.test/v1/pricing", req.Uri.ToString());
        Assert.Null(req.ContentType);
        AssertHeaders(req);

        Assert.Equal("usd", p.Currency);
        Assert.Equal(2, p.PriceBookVersion);
        Assert.Equal(30, p.FreeMinutes);
        Assert.False(p.FreeMinutesNeedCard);
        Assert.Equal("second", p.Billing.Unit);
        Assert.Equal(1, p.Billing.MinimumSeconds);
        Assert.Equal(1, p.Billing.RoundUpToSeconds);
        Assert.Equal(2, p.Packs.Count);
        var starter = p.Packs[0];
        Assert.Equal("starter", starter.Code);
        Assert.Equal("Starter", starter.Name);
        Assert.Equal(200, starter.Minutes);
        Assert.Equal(1000, starter.PriceCents);
        Assert.Equal("10.00", starter.PriceUsd);
        Assert.Equal("5", starter.RateCentsPerMinute);
        Assert.Equal("0.05", starter.RateUsdPerMinute);
        // Money stays exact: decimal strings, as sent.
        Assert.Equal("4.5", p.Packs[1].RateCentsPerMinute);
        Assert.Equal("0.045", p.Packs[1].RateUsdPerMinute);
        Assert.Equal("1125.00", p.Packs[1].PriceUsd);
        Assert.Equal(112500, p.Packs[1].PriceCents);
        Assert.Equal(12, p.Expiry.Months);
        Assert.True(p.Expiry.AppliesToFreeMinutes);
        Assert.Null(p.Usage);
        Assert.Equal(2, p.Raw.GetProperty("price_book_version").GetInt32());
    }

    [Fact]
    public async Task PricingWorksWithoutAKey()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LITTLEVOICE_API_KEY")))
        {
            return; // the environment supplies a key; nothing to check
        }
        using var t = new TestClient(o => o.ApiKey = null);
        t.Handler.RespondJson(200, Pricing);

        await t.Client.PricingAsync();

        var req = Assert.Single(t.Handler.Requests);
        Assert.Null(req.Headers.Authorization);
        AssertHeaders(req, keyed: false);
    }

    [Fact]
    public async Task PricingUnavailableIsRetriedThenThrown()
    {
        using var t = new TestClient();
        for (var i = 0; i < 3; i++)
        {
            t.Handler.RespondJson(503, Bodies.Error("pricing_unavailable", "Prices can't be loaded right now."));
        }

        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.PricingAsync());

        Assert.Equal(503, e.StatusCode);
        Assert.Equal(ErrorCodes.PricingUnavailable, e.Code);
        Assert.Equal(3, t.Handler.Requests.Count);
    }

    // ---- offers ----

    [Fact]
    public async Task OffersGetsAndParsesEveryField()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Offers);

        var r = await t.Client.OffersAsync();

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("http://lv.test/v1/offers", req.Uri.ToString());
        Assert.Null(req.ContentType);
        AssertHeaders(req);

        Assert.Equal(2, r.Offers.Count);
        var o = r.Offers[0];
        Assert.Equal("6f1c2a9e-1111-4c1e-9a3b-0d2f4c5e6a7b", o.Id);
        Assert.Equal("District plan", o.Name);
        Assert.Equal(50000, o.Minutes);
        Assert.Equal("0.035", o.RateUsdPerMinute);
        Assert.Equal("1750.00", o.PriceUsd);
        Assert.Equal("2027-01-31", o.LastBuyOn);
        Assert.Null(r.Offers[1].LastBuyOn);
        Assert.NotNull(r.Usage);
        Assert.Equal(120.5, r.Usage!.MinutesRemaining);
    }

    [Fact]
    public async Task OffersEmptyList()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, """{"offers": []}""");

        var r = await t.Client.OffersAsync();

        Assert.Empty(r.Offers);
        Assert.Null(r.Usage);
    }

    [Fact]
    public async Task OffersWithoutKeyIsAuthenticationException()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(401, Bodies.Error("invalid_api_key", "Custom offers need an API key."));

        var e = await Assert.ThrowsAsync<AuthenticationException>(() => t.Client.OffersAsync());

        Assert.Equal(ErrorCodes.InvalidApiKey, e.Code);
        Assert.Single(t.Handler.Requests);
    }

    [Fact]
    public async Task A401WithoutAKeySaysWhereToGetOne()
    {
        using var t = new TestClient(o => o.ApiKey = "");
        t.Handler.RespondJson(401, Bodies.Error("invalid_api_key", "Custom offers need an API key."));

        var e = await Assert.ThrowsAsync<AuthenticationException>(() => t.Client.OffersAsync());

        Assert.StartsWith("Custom offers need an API key.", e.Message);
        Assert.Contains("LITTLEVOICE_API_KEY", e.Message);
        Assert.Contains("https://littlevoicelabs.com/signup", e.Message);
    }

    // ---- purchases ----

    [Fact]
    public async Task PurchasesGetsAndParsesEveryField()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(200, Purchases);

        var r = await t.Client.PurchasesAsync();

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("http://lv.test/v1/purchases", req.Uri.ToString());
        Assert.Null(req.ContentType);
        AssertHeaders(req);

        Assert.Equal(2, r.Purchases.Count);
        var paid = r.Purchases[0];
        Assert.Equal("aaaaaaaa-0000-4000-8000-000000000001", paid.CheckoutId);
        Assert.Equal("starter", paid.PackCode);
        Assert.Null(paid.OfferId);
        Assert.Equal("Starter", paid.Name);
        Assert.Equal(200, paid.Minutes);
        Assert.Equal("10.00", paid.PriceUsd);
        Assert.Equal(PurchaseStatuses.Paid, paid.Status);
        Assert.Equal("2026-12-20T10:15:00.123456+00:00", paid.CreatedAt);
        Assert.Equal("2026-12-20T10:16:02+00:00", paid.PaidAt);

        var pending = r.Purchases[1];
        Assert.Null(pending.PackCode);
        Assert.Equal("6f1c2a9e-1111-4c1e-9a3b-0d2f4c5e6a7b", pending.OfferId);
        Assert.Equal(50000, pending.Minutes);
        Assert.Equal("1750.00", pending.PriceUsd);
        Assert.Equal(PurchaseStatuses.PaymentPending, pending.Status);
        Assert.Null(pending.PaidAt);
        Assert.Equal("payg", r.Usage!.Tier);
    }

    [Fact]
    public async Task PurchasesIsRetriedOn503()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(503, Bodies.Error("service_unavailable", "Try again."))
            .RespondJson(200, """{"purchases": []}""");

        var r = await t.Client.PurchasesAsync();

        Assert.Empty(r.Purchases);
        Assert.Equal(2, t.Handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(0.5) }, t.Delays);
    }

    // ---- checkout ----

    [Fact]
    public async Task CheckoutPackPostsJsonAndParsesEveryField()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(201, Checkout(withUsage: true));

        var c = await t.Client.CheckoutAsync(pack: "starter");

        var req = Assert.Single(t.Handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://lv.test/v1/checkout", req.Uri.ToString());
        Assert.Equal("application/json", req.ContentType);
        Assert.Equal("""{"pack":"starter"}""", req.Body);
        AssertHeaders(req);

        Assert.Equal("bbbbbbbb-0000-4000-8000-000000000003", c.CheckoutId);
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_test_123", c.CheckoutUrl);
        Assert.Equal("starter", c.Purchase.PackCode);
        Assert.Null(c.Purchase.OfferId);
        Assert.Equal("Starter", c.Purchase.Name);
        Assert.Equal(200, c.Purchase.Minutes);
        Assert.Equal("10.00", c.Purchase.PriceUsd);
        Assert.Equal(2, c.Purchase.PriceBookVersion);
        Assert.Equal(120.5, c.Usage!.MinutesRemaining);
    }

    [Fact]
    public async Task CheckoutOfferSendsOnlyTheOffer()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(201, """
        {"checkout_id":"c1","checkout_url":"https://checkout.stripe.com/x",
         "purchase":{"pack_code":null,"offer_id":"6f1c2a9e-1111-4c1e-9a3b-0d2f4c5e6a7b","name":"District plan","minutes":50000,"price_usd":"1750.00","price_book_version":2}}
        """);

        var c = await t.Client.CheckoutAsync(offer: "6f1c2a9e-1111-4c1e-9a3b-0d2f4c5e6a7b");

        Assert.Equal("""{"offer":"6f1c2a9e-1111-4c1e-9a3b-0d2f4c5e6a7b"}""", Assert.Single(t.Handler.Requests).Body);
        Assert.Null(c.Purchase.PackCode);
        Assert.Equal("6f1c2a9e-1111-4c1e-9a3b-0d2f4c5e6a7b", c.Purchase.OfferId);
        Assert.Null(c.Usage);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("starter", "6f1c2a9e")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, "")]
    [InlineData(null, " \t")]
    [InlineData("starter", " ")]
    public async Task CheckoutNeedsExactlyOneOfPackOrOffer(string? pack, string? offer)
    {
        using var t = new TestClient();

        await Assert.ThrowsAsync<ArgumentException>(() => t.Client.CheckoutAsync(pack, offer));

        Assert.Empty(t.Handler.Requests);
    }

    [Theory]
    [InlineData(404, "unknown_pack")]
    [InlineData(422, "invalid_request")]
    [InlineData(503, "billing_unavailable")]
    [InlineData(502, "bad_gateway")]
    public async Task CheckoutErrorsAreNeverRetried(int status, string code)
    {
        using var t = new TestClient();
        for (var i = 0; i < 3; i++)
        {
            t.Handler.RespondJson(status, Bodies.Error(code, "No."), retryAfter: "1");
        }

        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.CheckoutAsync(pack: "starter"));

        Assert.Equal(status, e.StatusCode);
        Assert.Equal(code, e.Code);
        Assert.Single(t.Handler.Requests);
        Assert.Empty(t.Delays);
    }

    [Fact]
    public async Task CheckoutBillingUnavailableIsAPlainApiException()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(503, Bodies.Error("billing_unavailable", "Buying minutes isn't open yet."));

        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.CheckoutAsync(pack: "starter"));

        Assert.Equal(typeof(ApiException), e.GetType());
        Assert.Equal(ErrorCodes.BillingUnavailable, e.Code);
        Assert.Single(t.Handler.Requests);
    }

    [Fact]
    public async Task Checkout429IsNotRetried()
    {
        using var t = new TestClient();
        t.Handler.RespondJson(429, Bodies.Error("rate_limited", "Slow down."), retryAfter: "1")
            .RespondJson(201, Checkout(withUsage: false));

        await Assert.ThrowsAsync<RateLimitException>(() => t.Client.CheckoutAsync(pack: "starter"));

        Assert.Single(t.Handler.Requests);
        Assert.Empty(t.Delays);
    }

    [Fact]
    public async Task CheckoutConnectionErrorIsNotRetried()
    {
        using var t = new TestClient();
        t.Handler.Throw(new HttpRequestException("reset")).RespondJson(201, Checkout(withUsage: false));

        await Assert.ThrowsAsync<ApiConnectionException>(() => t.Client.CheckoutAsync(pack: "starter"));

        Assert.Single(t.Handler.Requests);
        Assert.Empty(t.Delays);
    }

    [Fact]
    public async Task CheckoutTimeoutIsNotRetried()
    {
        using var t = new TestClient(o => o.Timeout = TimeSpan.FromMilliseconds(50));
        t.Handler.Hang().RespondJson(201, Checkout(withUsage: false));

        await Assert.ThrowsAsync<ApiTimeoutException>(() => t.Client.CheckoutAsync(pack: "starter"));

        Assert.Single(t.Handler.Requests);
        Assert.Empty(t.Delays);
    }
}

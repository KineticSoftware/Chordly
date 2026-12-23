using Chordly.Monetization;
using Chordly.Tests.Support;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tests.Monetization;

/// <summary>How SKUs, entitlements and subscriptions are written.</summary>
public class MonetizationTextTests
{
    private static async Task<Entitlement> EntitlementAsync(string json)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/applications/1/entitlements/2", json);
        return await discord.CreateClient().GetEntitlementAsync(1, 2, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static async Task<Subscription> SubscriptionAsync(string skuIds)
    {
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Get, "/skus/3/subscriptions/4",
            $$"""{"id":"4","user_id":"5","sku_ids":{{skuIds}},"entitlement_ids":[],"current_period_start":"2026-01-01T00:00:00+00:00","current_period_end":"2026-02-01T00:00:00+00:00","status":0}""");
        return await discord.CreateClient().GetSkuSubscriptionAsync(3, 4, cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Skus_are_listed_with_their_slugs()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/applications/1/skus", """[{"id":"3","type":5,"application_id":"1","name":"Gold","slug":"gold","flags":4}]""");

        var skus = await discord.CreateClient().GetSkusAsync(1, cancellationToken: TestContext.Current.CancellationToken);

        Assert.StartsWith("Retrieved 1 SKUs:\n- Gold (ID: 3) | ", MonetizationText.Skus(skus), StringComparison.Ordinal);
        Assert.EndsWith(" | slug gold", MonetizationText.Skus(skus), StringComparison.Ordinal);
        Assert.Equal("No SKUs found for this application.", MonetizationText.Skus([]));
    }

    [Fact]
    public async Task An_entitlement_says_who_has_it_its_state_and_its_dates()
    {
        var full = await EntitlementAsync("""{"id":"2","sku_id":"3","application_id":"1","user_id":"5","guild_id":"6","type":8,"deleted":true,"consumed":true,"starts_at":"2026-01-01T00:00:00+00:00","ends_at":"2026-03-01T00:00:00+00:00"}""");
        var bare = await EntitlementAsync("""{"id":"2","sku_id":"3","application_id":"1","type":8,"deleted":false}""");

        Assert.Equal($"Entitlement 2 | SKU 3 | {full.Type} | user 5 | server 6 | deleted | consumed | 2026-01-01 to 2026-03-01", MonetizationText.One(full));
        Assert.Equal($"Entitlement 2 | SKU 3 | {bare.Type} | ? to no end", MonetizationText.One(bare));
        Assert.Equal("Retrieved 1 entitlements:\n- " + MonetizationText.One(bare), MonetizationText.Entitlements([bare]));
        Assert.Equal("No entitlements found.", MonetizationText.Entitlements([]));
    }

    [Fact]
    public async Task A_subscription_says_its_period_and_skus()
    {
        var two = await SubscriptionAsync("""["7","8"]""");
        var none = await SubscriptionAsync("[]");

        Assert.Equal($"Subscription 4 | user 5 | {two.Status} | period 2026-01-01 to 2026-02-01 | SKUs 7, 8", MonetizationText.One(two));
        Assert.EndsWith(" | SKUs ", MonetizationText.One(none), StringComparison.Ordinal);
        Assert.Equal("Retrieved 1 subscriptions:\n- " + MonetizationText.One(two), MonetizationText.Subscriptions([two]));
        Assert.Equal("No subscriptions found.", MonetizationText.Subscriptions([]));
    }
}

using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Monetization;

/// <summary>Allocation budgets for the entitlement and subscription lists (R-071).</summary>
public class MonetizationTextAllocationTests
{
    [Fact]
    public async Task A_list_of_entitlements_costs_little_more_than_the_text()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => $$"""{"id":"{{i}}","sku_id":"3","application_id":"1","user_id":"5","type":8,"deleted":false,"starts_at":"2026-01-01T00:00:00+00:00","ends_at":null}""")) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/applications/1/entitlements", json);
        var entitlements = await discord.CreateClient().GetEntitlementsAsync(1).Take(50).ToListAsync(TestContext.Current.CancellationToken);
        var text = Chordly.Monetization.MonetizationText.Entitlements(entitlements);

        var bytes = AllocationMeter.PerCall(() => Chordly.Monetization.MonetizationText.Entitlements(entitlements), 50);

        // Besides the final string: about 80 B a line while tier-0 code still boxes the enum and the start date (these have no end date).
        Assert.True(bytes <= (text.Length * 2) + 6_000, $"MonetizationText.Entitlements(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    [Fact]
    public async Task A_list_of_subscriptions_costs_little_more_than_the_text()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => $$"""{"id":"{{i}}","user_id":"5","sku_ids":["7","8"],"entitlement_ids":[],"current_period_start":"2026-01-01T00:00:00+00:00","current_period_end":"2026-02-01T00:00:00+00:00","status":0}""")) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/skus/3/subscriptions", json);
        var subscriptions = await discord.CreateClient().GetSkuSubscriptionsAsync(3).Take(50).ToListAsync(TestContext.Current.CancellationToken);
        var text = Chordly.Monetization.MonetizationText.Subscriptions(subscriptions);

        var bytes = AllocationMeter.PerCall(() => Chordly.Monetization.MonetizationText.Subscriptions(subscriptions), 50);

        // Besides the final string: about 110 B a line while tier-0 code still boxes the enum and the two dates.
        Assert.True(bytes <= (text.Length * 2) + 7_000, $"MonetizationText.Subscriptions(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }
}

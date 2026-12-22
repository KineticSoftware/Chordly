using System.Net;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Monetization;

/// <summary>get_monetization and consume_entitlement.</summary>
public class MonetizationToolsTests
{
    private const ulong SkuId = 930000000000000001;

    private const ulong EntitlementId = 940000000000000001;

    private const ulong UserId = 222222222222222222;

    private static readonly ulong App = FakeDiscordHandler.BotId;

    private static string Me => $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"carlbot","discriminator":"0","global_name":null,"avatar":null,"bot":true}""";

    private static string SkuJson => $$"""{"id":"{{SkuId}}","type":5,"application_id":"{{App}}","name":"Gold","slug":"gold","flags":4}""";

    private static string EntitlementJson(ulong id = EntitlementId)
        => $$"""{"id":"{{id}}","sku_id":"{{SkuId}}","application_id":"{{App}}","user_id":"{{UserId}}","type":8,"deleted":false,"starts_at":"2026-01-01T00:00:00+00:00","ends_at":null,"guild_id":null,"consumed":false}""";

    private static string SubscriptionJson => $$"""
        {"id":"960000000000000001","user_id":"{{UserId}}","sku_ids":["{{SkuId}}"],"entitlement_ids":["{{EntitlementId}}"],"renewal_sku_ids":null,
         "current_period_start":"2026-01-01T00:00:00+00:00","current_period_end":"2026-02-01T00:00:00+00:00","status":0,"canceled_at":null,"country":null}
        """;

    [Fact]
    public async Task Monetization_lists_skus_and_entitlements_and_shows_one_entitlement()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", Me)
            .On(HttpMethod.Get, $"/applications/{App}/skus", $"[{SkuJson}]")
            .On(HttpMethod.Get, $"/applications/{App}/entitlements", $"[{EntitlementJson()}]")
            .On(HttpMethod.Get, $"/applications/{App}/entitlements/{EntitlementId}", EntitlementJson());
        await using var server = await TestMcpServer.StartAsync(discord);

        var skus = await CallAsync(server, "get_monetization");
        var all = await CallAsync(server, "get_monetization", ("what", "entitlements"), ("userId", UserId.ToString()), ("excludeEnded", true), ("limit", 5));
        var one = await CallAsync(server, "get_monetization", ("what", "entitlements"), ("entitlementId", EntitlementId.ToString()));

        Assert.Contains($"- Gold (ID: {SkuId})", skus.Text, StringComparison.Ordinal);
        Assert.Contains($"Entitlement {EntitlementId} | SKU {SkuId}", all.Text, StringComparison.Ordinal);
        Assert.StartsWith($"Entitlement {EntitlementId}", one.Text, StringComparison.Ordinal);
        var query = discord.Requests.First(r => r.PathAndQuery.StartsWith($"/applications/{App}/entitlements?", StringComparison.Ordinal)).PathAndQuery;
        Assert.Contains($"user_id={UserId}", query, StringComparison.Ordinal);
        Assert.Contains("exclude_ended=true", query, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Subscriptions_need_a_sku_and_can_be_listed_or_shown()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", Me)
            .On(HttpMethod.Get, $"/skus/{SkuId}/subscriptions", $"[{SubscriptionJson}]")
            .On(HttpMethod.Get, $"/skus/{SkuId}/subscriptions/960000000000000001", SubscriptionJson);
        await using var server = await TestMcpServer.StartAsync(discord);

        var noSku = await CallAsync(server, "get_monetization", ("what", "subscriptions"));
        var list = await CallAsync(server, "get_monetization", ("what", "subscriptions"), ("skuId", SkuId.ToString()));
        var one = await CallAsync(server, "get_monetization", ("what", "subscriptions"), ("skuId", SkuId.ToString()), ("subscriptionId", "960000000000000001"));

        Assert.True(noSku.IsError);
        Assert.Contains("skuId", noSku.Text, StringComparison.Ordinal);
        Assert.Contains($"- Subscription 960000000000000001 | user {UserId}", list.Text, StringComparison.Ordinal);
        Assert.StartsWith("Subscription 960000000000000001", one.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Consuming_an_entitlement_posts_to_its_consume_route()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", Me)
            .On(HttpMethod.Post, $"/applications/{App}/entitlements/{EntitlementId}/consume", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "consume_entitlement", ("entitlementId", EntitlementId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Entitlement {EntitlementId} was marked as consumed.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bad_what_is_refused_before_calling_discord()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "get_monetization", ("what", "money"));

        Assert.True(isError);
        Assert.Contains("what must be one of", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }
}

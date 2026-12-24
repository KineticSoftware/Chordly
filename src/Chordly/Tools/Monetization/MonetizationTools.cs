using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using Chordly.Identity;
using Chordly.Monetization;
using ModelContextProtocol.Server;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Monetization;

/// <summary>The bot application's paid offers: SKUs, who has bought them, and subscriptions. Needs an application with monetization enabled.</summary>
[McpServerToolType]
[ToolGroup("Monetization")]
public sealed class MonetizationTools(RestClient rest, BotUser bot, GuildResolver guilds, AccessPolicy access)
{
    private const int MaxList = 100;

    /// <summary>
    /// Read the bot application's paid offers. what is skus (default: the products), entitlements (who owns what; give entitlementId for
    /// one, or filter by userId, guildId, skuIds and excludeEnded) or subscriptions (needs skuId; give subscriptionId for one, or filter
    /// by userId)
    /// </summary>
    /// <param name="what">skus, entitlements or subscriptions (default skus)</param>
    /// <param name="entitlementId">Show only this entitlement</param>
    /// <param name="skuId">For subscriptions: the SKU to look at</param>
    /// <param name="subscriptionId">For subscriptions: show only this subscription</param>
    /// <param name="userId">Only this user's entitlements or subscriptions</param>
    /// <param name="guildId">For entitlements: only this server's</param>
    /// <param name="skuIds">For entitlements: only these SKUs (comma-separated IDs)</param>
    /// <param name="excludeEnded">For entitlements: leave out ended ones</param>
    /// <param name="limit">Max rows to return (1-100, default 25)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_monetization", Title = "Get monetization", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(When = "Uses the bot application, not a server: no server permission. The application needs monetization enabled")]
    [Description("Read the bot application's paid offers. what is skus (default: the products), entitlements (who owns what; give entitlementId for one, or filter by userId, guildId, skuIds and excludeEnded) or subscriptions (needs skuId; give subscriptionId for one, or filter by userId)")]
    public async Task<string> GetMonetization(
        [Description("skus, entitlements or subscriptions (default skus)")] string? what = null,
        [Description("Show only this entitlement")] string? entitlementId = null,
        [Description("For subscriptions: the SKU to look at")] string? skuId = null,
        [Description("For subscriptions: show only this subscription")] string? subscriptionId = null,
        [Description("Only this user's entitlements or subscriptions")] string? userId = null,
        [Description("For entitlements: only this server's")] string? guildId = null,
        [Description("For entitlements: only these SKUs (comma-separated IDs)")] string? skuIds = null,
        [Description("For entitlements: leave out ended ones")] bool? excludeEnded = null,
        [Description("Max rows to return (1-100, default 25)")] int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var kind = what is null ? "skus" : ToolArguments.Choice(what, nameof(what), ("skus", "skus"), ("entitlements", "entitlements"), ("subscriptions", "subscriptions"));
        ToolArguments.Range(limit, 1, MaxList, nameof(limit));
        var app = await bot.IdAsync(cancellationToken);

        switch (kind)
        {
            case "skus":
                var skus = await DiscordErrors.RunAsync(() => rest.GetSkusAsync(app.Value, cancellationToken: cancellationToken));
                return MonetizationText.Skus(skus);

            case "entitlements":
                if (SnowflakeParser.Optional(entitlementId, nameof(entitlementId)) is { } oneEntitlement)
                {
                    return MonetizationText.One(await DiscordErrors.RunAsync(() => rest.GetEntitlementAsync(app.Value, oneEntitlement, cancellationToken: cancellationToken)));
                }

                var filter = new EntitlementsPaginationProperties
                {
                    UserId = UserId.Optional(userId, nameof(userId))?.Value,
                    // With a server list only one server's can be asked for, so the default server stands in.
                    GuildId = (GuildId.Optional(guildId, nameof(guildId)) ?? (access.LimitsServers && guilds.TryResolve(out var fallback) ? fallback : null))?.Value,
                    SkuIds = skuIds is null ? null : ToolArguments.Ids(skuIds, nameof(skuIds)),
                    ExcludeEnded = excludeEnded,
                    BatchSize = limit,
                };
                return MonetizationText.Entitlements(await DiscordErrors.RunAsync(async () => await rest.GetEntitlementsAsync(app.Value, filter).Take(limit).ToListAsync(cancellationToken)));

            default:
                var sku = SnowflakeParser.Require(skuId, nameof(skuId));
                if (SnowflakeParser.Optional(subscriptionId, nameof(subscriptionId)) is { } oneSubscription)
                {
                    return MonetizationText.One(await DiscordErrors.RunAsync(() => rest.GetSkuSubscriptionAsync(sku, oneSubscription, cancellationToken: cancellationToken)));
                }

                var subscriptionFilter = new SubscriptionPaginationProperties { UserId = UserId.Optional(userId, nameof(userId))?.Value, BatchSize = limit };
                return MonetizationText.Subscriptions(
                    await DiscordErrors.RunAsync(async () => await rest.GetSkuSubscriptionsAsync(sku, subscriptionFilter).Take(limit).ToListAsync(cancellationToken)));
        }
    }

    /// <summary>
    /// Mark a one-time purchase (a consumable) as used, after the buyer has received what they paid for. It cannot be undone; only
    /// consumable SKUs can be consumed
    /// </summary>
    /// <param name="entitlementId">ID of the entitlement to consume</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "consume_entitlement", Title = "Consume entitlement", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(When = "Uses the bot application, not a server: no server permission")]
    [Description("Mark a one-time purchase (a consumable) as used, after the buyer has received what they paid for. It cannot be undone; only consumable SKUs can be consumed")]
    public async Task<string> ConsumeEntitlement(
        [Description("ID of the entitlement to consume")] string entitlementId,
        CancellationToken cancellationToken = default)
    {
        var id = SnowflakeParser.Require(entitlementId, nameof(entitlementId));
        var app = await bot.IdAsync(cancellationToken);
        await DiscordErrors.RunAsync(() => rest.ConsumeEntitlementAsync(app.Value, id, cancellationToken: cancellationToken));
        return $"Entitlement {id.ToString(CultureInfo.InvariantCulture)} was marked as consumed.";
    }
}

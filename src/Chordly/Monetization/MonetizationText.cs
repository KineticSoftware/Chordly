using System.Globalization;
using System.Text;
using Chordly.Common;
using NetCord.Rest;
using NetCord;

namespace Chordly.Monetization;

/// <summary>How SKUs, entitlements and subscriptions are written for the model.</summary>
internal static class MonetizationText
{
    /// <summary>Lists the application's SKUs, or says there are none.</summary>
    /// <param name="skus">The SKUs.</param>
    /// <returns>The text.</returns>
    public static string Skus(IReadOnlyList<Sku> skus)
        => skus.Count == 0
            ? "No SKUs found for this application."
            : ListText.Build("SKUs", skus.Count, skus, static (sb, s) => sb.Append("- ").Append(s.Name).Append(" (ID: ").Append(s.Id).Append(CultureInfo.InvariantCulture, $") | {s.Type} | slug ").Append(s.Slug));

    /// <summary>Lists entitlements, one line each, or says there are none.</summary>
    /// <param name="entitlements">The entitlements.</param>
    /// <returns>The text.</returns>
    public static string Entitlements(IReadOnlyList<Entitlement> entitlements)
        => entitlements.Count == 0
            ? "No entitlements found."
            : ListText.Build("entitlements", entitlements.Count, entitlements, static (sb, e) => Append(sb.Append("- "), e));

    /// <summary>One entitlement: what it is for, who has it and when.</summary>
    /// <param name="entitlement">The entitlement.</param>
    /// <returns>The line.</returns>
    public static string One(Entitlement entitlement)
    {
        var sb = StringBuilders.Rent();
        Append(sb, entitlement);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Lists subscriptions, one line each, or says there are none.</summary>
    /// <param name="subscriptions">The subscriptions.</param>
    /// <returns>The text.</returns>
    public static string Subscriptions(IReadOnlyList<Subscription> subscriptions)
        => subscriptions.Count == 0
            ? "No subscriptions found."
            : ListText.Build("subscriptions", subscriptions.Count, subscriptions, static (sb, s) => Append(sb.Append("- "), s));

    /// <summary>One subscription: who, its state, the current period and the SKUs.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>The line.</returns>
    public static string One(Subscription subscription)
    {
        var sb = StringBuilders.Rent();
        Append(sb, subscription);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Adds what is known about an entitlement.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="e">The entitlement.</param>
    private static void Append(StringBuilder sb, Entitlement e)
    {
        sb.Append(CultureInfo.InvariantCulture, $"Entitlement {e.Id} | SKU {e.SkuId} | {e.Type}");
        if (e.UserId is { } user)
        {
            sb.Append(" | user ").Append(user);
        }

        if (e.GuildId is { } guild)
        {
            sb.Append(" | server ").Append(guild);
        }

        if (e.Deleted)
        {
            sb.Append(" | deleted");
        }

        if (e.Consumed == true)
        {
            sb.Append(" | consumed");
        }

        sb.Append(" | ");
        if (e.StartsAt is { } start)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{start:yyyy-MM-dd}");
        }
        else
        {
            sb.Append('?');
        }

        sb.Append(" to ");
        if (e.EndsAt is { } end)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{end:yyyy-MM-dd}");
        }
        else
        {
            sb.Append("no end");
        }
    }

    /// <summary>Adds what is known about a subscription.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="s">The subscription.</param>
    private static void Append(StringBuilder sb, Subscription s)
    {
        sb.Append(CultureInfo.InvariantCulture, $"Subscription {s.Id} | user {s.UserId} | {s.Status} | period {s.CurrentPeriodStart:yyyy-MM-dd} to {s.CurrentPeriodEnd:yyyy-MM-dd} | SKUs ");
        var skus = s.SkuIds;
        for (var i = 0; i < skus.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(skus[i]);
        }
    }
}

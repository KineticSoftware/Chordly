using System.Text;
using Chordly.Access;
using Chordly.Tests.Support;
using NetCord;

namespace Chordly.Tests.Access;

public class PermissionCatalogTests
{
    [Fact]
    public void Every_tool_declares_its_permissions()
    {
        var missing = PermissionCatalog.All.Where(t => !t.Declared).Select(t => t.Tool).ToList();

        Assert.True(missing.Count == 0, $"Add [RequiresDiscordPermissions] to: {string.Join(", ", missing)}");
    }

    [Fact]
    public void No_tool_asks_for_administrator()
    {
        Assert.DoesNotContain(PermissionCatalog.All, t => ((t.Required | t.Optional) & Permissions.Administrator) != 0);
    }

    [Fact]
    public void Tool_names_and_method_names_are_unique()
    {
        Assert.Equal(PermissionCatalog.All.Count, PermissionCatalog.All.Select(t => t.Tool).Distinct().Count());
        Assert.Equal(PermissionCatalog.All.Count, PermissionCatalog.All.Select(t => t.Method).Distinct().Count());
    }

    [Fact]
    public void Every_permission_a_tool_uses_has_a_portal_label()
    {
        foreach (var tool in PermissionCatalog.All)
        {
            var all = tool.Required | tool.Optional;
            Assert.Equal(System.Numerics.BitOperations.PopCount((ulong)all), PermissionCatalog.Labels(all).Count);
        }
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData((ulong)Permissions.ViewChannel)]
    [InlineData((ulong)(Permissions.ViewChannel | Permissions.SendMessages | Permissions.BypassSlowmode))]
    [InlineData(ulong.MaxValue)]
    public void Appended_labels_are_the_list_of_labels_separated_by_commas(ulong permissions)
    {
        var sb = new StringBuilder();

        PermissionCatalog.AppendLabels(sb, (Permissions)permissions);

        Assert.Equal(string.Join(", ", PermissionCatalog.Labels((Permissions)permissions)), sb.ToString());
    }

    [Fact]
    public void Labels_round_trip_in_bit_order()
    {
        Assert.True(PermissionCatalog.TryParseLabels("Manage Channels, View Channels", out var parsed));
        Assert.Equal(Permissions.ManageChannels | Permissions.ViewChannel, parsed);
        Assert.Equal(["Manage Channels", "View Channels"], PermissionCatalog.Labels(parsed));
        Assert.Equal("1040", PermissionCatalog.ToInteger(parsed));
    }

    [Theory]
    [InlineData("-")]
    [InlineData("")]
    public void No_labels_means_no_permissions(string text)
    {
        Assert.True(PermissionCatalog.TryParseLabels(text, out var parsed));
        Assert.Equal((Permissions)0, parsed);
    }

    [Fact]
    public void Unknown_label_is_rejected()
    {
        Assert.False(PermissionCatalog.TryParseLabels("Manage Channels, Make Coffee", out _));
    }

    [Fact]
    public void Invite_url_uses_bot_scope_only()
    {
        var url = PermissionCatalog.InviteUrl("123", Permissions.ViewChannel, "456");

        Assert.Equal("https://discord.com/oauth2/authorize?client_id=123&scope=bot&permissions=1024&guild_id=456&disable_guild_select=true", url);
        Assert.DoesNotContain("applications.commands", url, StringComparison.Ordinal);
        Assert.Contains("scope=bot%20applications.commands&", PermissionCatalog.InviteUrl("123", Permissions.ViewChannel, null, commands: true), StringComparison.Ordinal);
    }

    [Fact]
    public void Group_union_covers_only_the_chosen_groups()
    {
        Assert.Equal(
            Permissions.ViewChannel | Permissions.ManageChannels | Permissions.ManageRoles | Permissions.ManageWebhooks | Permissions.Connect | Permissions.MuteUsers | Permissions.MoveUsers,
            PermissionCatalog.Union(["Channels"]));
        Assert.Equal(
            Permissions.ViewChannel | Permissions.SendMessages | Permissions.ReadMessageHistory | Permissions.AddReactions | Permissions.PinMessages,
            PermissionCatalog.Union(["messages"]));
        Assert.True(PermissionCatalog.Union(["Messages"], includeOptional: true).HasFlag(Permissions.ManageMessages));
    }

    [Fact]
    public void Permissions_document_matches_the_code_for_implemented_tools()
    {
        var path = RepoRoot.File("docs", "PERMISSIONS.md");
        var rows = File.ReadAllLines(path)
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|', StringSplitOptions.TrimEntries))
            .Where(c => c.Length >= 6 && c[1].StartsWith('`') && c[1].EndsWith('`'))
            .ToDictionary(c => c[1].Trim('`'), c => c);

        foreach (var tool in PermissionCatalog.All)
        {
            Assert.True(rows.TryGetValue(tool.Tool, out var cells), $"docs/PERMISSIONS.md has no row for {tool.Tool}. Regenerate the matrix.");
            Assert.True(PermissionCatalog.TryParseLabels(cells![2], out var needs), $"{tool.Tool}: unknown label in 'Needs'");
            Assert.True(PermissionCatalog.TryParseLabels(cells[3], out var optional), $"{tool.Tool}: unknown label in 'Also needs when'");
            Assert.True(needs == tool.Required, $"{tool.Tool}: docs say [{cells[2]}] but code requires [{string.Join(", ", PermissionCatalog.Labels(tool.Required))}]");
            Assert.True(optional == tool.Optional, $"{tool.Tool}: docs say optional [{cells[3]}] but code says [{string.Join(", ", PermissionCatalog.Labels(tool.Optional))}]");
            Assert.Equal("implemented", cells[4]);
        }
    }
}

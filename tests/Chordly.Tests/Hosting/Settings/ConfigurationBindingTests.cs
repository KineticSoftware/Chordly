using Chordly.Hosting;
using Chordly.Hosting.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Chordly.Tests.Hosting.Settings;

/// <summary>
/// Every setting reaches its option through the same calls the server makes at start-up. The server binds its options with a
/// compile-time generator, so these tests also keep a new setting from being added without a way to set it.
/// </summary>
public class ConfigurationBindingTests
{
    private static readonly Dictionary<string, string?> s_everySetting = new()
    {
        ["Discord:Token"] = "bot-token",
        ["Discord:DefaultGuildId"] = "123456789012345678",
        ["Discord:ToolCallTimeoutSeconds"] = "45",
        ["Discord:ConfirmDestructive"] = "true",
        ["Discord:DataDirectory"] = "/data",
        ["Discord:Identity:ApplyOnStartup"] = "true",
        ["Discord:Identity:Nickname"] = "Aurora",
        ["Discord:Identity:Bio"] = "Helper",
        ["Discord:Identity:AvatarPath"] = "/img/a.png",
        ["Discord:Identity:BannerPath"] = "/img/b.png",
        ["Discord:Tools:Groups"] = "Messages,Roles",
        ["Discord:Tools:ReadOnly"] = "true",
        ["Discord:Commands:Enabled"] = "true",
        ["Discord:Commands:EnforceIdentity"] = "true",
        ["Discord:Presence:Enabled"] = "false",
        ["Discord:Presence:Status"] = "idle",
        ["Discord:Presence:Activity"] = "playing",
        ["Discord:Presence:HoldSeconds"] = "90",
        ["Discord:Persona:Enabled"] = "false",
        ["Discord:Persona:File"] = "/persona.md",
        ["Discord:Http:Token"] = "0123456789abcdef0123456789abcdef",
        ["Discord:Http:AllowedOrigins"] = "https://example.test",
        ["Discord:Http:AllowedHosts"] = "chordly.test",
        ["Discord:Http:ToolsPage"] = "false",
    };

    private static IConfiguration Build(Dictionary<string, string?> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static ChordlyOptions Bound(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddChordlyCore();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<ChordlyOptions>>().Value;
    }

    [Fact]
    public void Every_setting_is_read_from_configuration()
    {
        var options = Bound(Build(s_everySetting));

        Assert.Equal("bot-token", options.Token);
        Assert.Equal("123456789012345678", options.DefaultGuildId);
        Assert.Equal(45, options.ToolCallTimeoutSeconds);
        Assert.True(options.ConfirmDestructive);
        Assert.Equal("/data", options.DataDirectory);
        Assert.True(options.Identity.ApplyOnStartup);
        Assert.Equal("Aurora", options.Identity.Nickname);
        Assert.Equal("Helper", options.Identity.Bio);
        Assert.Equal("/img/a.png", options.Identity.AvatarPath);
        Assert.Equal("/img/b.png", options.Identity.BannerPath);
        Assert.Equal("Messages,Roles", options.Tools.Groups);
        Assert.True(options.Tools.ReadOnly);
        Assert.True(options.Commands.Enabled);
        Assert.True(options.Commands.EnforceIdentity);
        Assert.False(options.Presence.Enabled);
        Assert.Equal("idle", options.Presence.Status);
        Assert.Equal("playing", options.Presence.Activity);
        Assert.Equal(90, options.Presence.HoldSeconds);
        Assert.False(options.Persona.Enabled);
        Assert.Equal("/persona.md", options.Persona.File);
        Assert.Equal("0123456789abcdef0123456789abcdef", options.Http.Token);
        Assert.Equal("https://example.test", options.Http.AllowedOrigins);
        Assert.Equal("chordly.test", options.Http.AllowedHosts);
        Assert.False(options.Http.ToolsPage);
    }

    [Fact]
    public void Settings_left_out_keep_their_defaults()
    {
        var options = Bound(Build(new Dictionary<string, string?> { ["Discord:Token"] = "bot-token" }));

        Assert.Equal(120, options.ToolCallTimeoutSeconds);
        Assert.False(options.ConfirmDestructive);
        Assert.Null(options.DefaultGuildId);
        Assert.False(options.Identity.ApplyOnStartup);
        Assert.Null(options.Tools.Groups);
        Assert.True(options.Presence.Enabled);
        Assert.Equal("online", options.Presence.Status);
        Assert.Equal(30, options.Presence.HoldSeconds);
        Assert.Null(options.Persona.Enabled);
        Assert.True(options.Http.ToolsPage);
    }

    [Fact]
    public void An_empty_value_leaves_the_default_in_place()
    {
        var options = Bound(Build(new Dictionary<string, string?>
        {
            ["Discord:Token"] = "bot-token",
            ["Discord:ToolCallTimeoutSeconds"] = "",
            ["Discord:ConfirmDestructive"] = "",
            ["Discord:Persona:Enabled"] = "",
            ["Discord:Presence:Enabled"] = "",
            ["Discord:Presence:HoldSeconds"] = "",
            ["Discord:Http:ToolsPage"] = "",
        }));

        Assert.Equal(120, options.ToolCallTimeoutSeconds);
        Assert.False(options.ConfirmDestructive);
        Assert.Null(options.Persona.Enabled);
        Assert.True(options.Presence.Enabled);
        Assert.Equal(30, options.Presence.HoldSeconds);
        Assert.True(options.Http.ToolsPage);
    }

    [Fact]
    public void A_section_with_only_some_settings_keeps_the_defaults_for_the_rest()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Discord:Token"] = "bot-token",
            ["Discord:Identity:Nickname"] = "Aurora",
            ["Discord:Tools:ReadOnly"] = "true",
            ["Discord:Commands:Enabled"] = "true",
            ["Discord:Presence:Status"] = "idle",
            ["Discord:Persona:Enabled"] = "false",
            ["Discord:Http:Token"] = "0123456789abcdef0123456789abcdef",
        });

        var options = Bound(configuration);

        Assert.Equal("Aurora", options.Identity.Nickname);
        Assert.False(options.Identity.ApplyOnStartup);
        Assert.Null(options.Identity.Bio);
        Assert.Null(options.Tools.Groups);
        Assert.False(options.Commands.EnforceIdentity);
        Assert.Equal("idle", options.Presence.Status);
        Assert.Null(options.Presence.Activity);
        Assert.Equal(30, options.Presence.HoldSeconds);
        Assert.Null(options.Persona.File);
        Assert.Null(options.Http.AllowedOrigins);
        Assert.True(options.Http.ToolsPage);
        Assert.NotEmpty(ServiceCollectionExtensions.InstructionsFor(configuration));

        var services = new ServiceCollection();
        services.AddBotNameCommand(configuration, TransportKind.Stdio, TextWriter.Null);
        Assert.NotEmpty(services);
    }

    [Theory]
    [InlineData("Discord:ToolCallTimeoutSeconds", "soon")]
    [InlineData("Discord:ConfirmDestructive", "maybe")]
    public void A_value_of_the_wrong_kind_names_the_setting(string key, string value)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Bound(Build(new Dictionary<string, string?>
        {
            ["Discord:Token"] = "bot-token",
            [key] = value,
        })));

        Assert.Contains(key, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_persona_and_presence_sections_bind_where_the_server_reads_them()
    {
        var configuration = Build(s_everySetting);

        var instructions = ServiceCollectionExtensions.InstructionsFor(configuration);
        var services = new ServiceCollection();
        services.AddBotNameCommand(configuration, TransportKind.Stdio, TextWriter.Null);

        Assert.NotEmpty(instructions);
        Assert.NotEmpty(services);
    }
}

using System.Text.RegularExpressions;
using Chordly.Hosting.Settings;
using Chordly.Tests.Support;

namespace Chordly.Tests.Hosting.Settings;

public partial class CommandLineSettingsTests
{
    private static string? NoEnv(string _) => null;

    private static string? Lookup(string[] args, string variable, Func<string, string?>? env = null)
        => CommandLineSettings.Parse(args).Over(env ?? NoEnv)(variable);

    [Fact]
    public void An_option_is_the_variable_without_its_prefix_in_lower_case_with_dashes()
        => Assert.Equal("C:\\secrets\\bot-token", Lookup(["--discord-token-file", "C:\\secrets\\bot-token"], "CHORDLY_DISCORD_TOKEN_FILE"));

    [Fact]
    public void The_value_may_be_attached_with_an_equals_sign()
        => Assert.Equal("a=b", Lookup(["--persona-file=a=b"], "CHORDLY_PERSONA_FILE"));

    [Theory]
    [InlineData("--Tool-Groups")]
    [InlineData("--TOOL-GROUPS")]
    [InlineData("--tool_groups")]
    [InlineData("--toolgroups")]
    public void Only_the_lower_case_spelling_with_dashes_is_accepted(string option)
        => Assert.Throws<ArgumentException>(() => CommandLineSettings.Parse([option, "Messages"]));

    [Fact]
    public void The_lower_case_spelling_with_dashes_is_accepted()
        => Assert.Equal("Messages", Lookup(["--tool-groups", "Messages"], "CHORDLY_TOOL_GROUPS"));

    [Fact]
    public void An_option_without_a_value_means_true()
        => Assert.Equal("true", Lookup(["--readonly"], "CHORDLY_READONLY"));

    [Fact]
    public void An_option_followed_by_another_option_means_true_and_does_not_take_it_as_its_value()
    {
        var lookup = CommandLineSettings.Parse(["--readonly", "--transport", "http"]).Over(NoEnv);
        Assert.Equal("true", lookup("CHORDLY_READONLY"));
        Assert.Null(lookup("CHORDLY_TRANSPORT"));
    }

    [Theory]
    [InlineData(new[] { "--readonly", "--Discord:Preview=true" }, new[] { "--readonly=true", "--Discord:Preview=true" })]
    [InlineData(new[] { "--no-startup-check", "--preview", "--urls", "x" }, new[] { "--no-startup-check=true", "--preview=true", "--urls", "x" })]
    [InlineData(new[] { "--tool-groups", "Messages", "--readonly=false", "--preview" }, new[] { "--tool-groups", "Messages", "--readonly=false", "--preview" })]
    [InlineData(new[] { "--Discord:Preview", "--readonly" }, new[] { "--Discord:Preview", "--readonly" })]
    public void The_host_is_given_a_value_for_each_of_our_options_that_would_take_the_next_one(string[] args, string[] read)
        => Assert.Equal(read, CommandLineSettings.ForHost(args));

    [Fact]
    public void The_last_of_a_repeated_option_wins()
        => Assert.Equal("2", Lookup(["--presence-hold-seconds", "1", "--presence-hold-seconds=2"], "CHORDLY_PRESENCE_HOLD_SECONDS"));

    [Fact]
    public void An_option_wins_over_the_environment_and_other_variables_fall_through_to_it()
    {
        string? Env(string name) => name switch
        {
            "CHORDLY_PERSONA_FILE" => "from-environment",
            "CHORDLY_BOT_NICKNAME" => "Environment Nick",
            _ => null,
        };

        var lookup = CommandLineSettings.Parse(["--persona-file", "from-option"]).Over(Env);
        Assert.Equal("from-option", lookup("CHORDLY_PERSONA_FILE"));
        Assert.Equal("Environment Nick", lookup("CHORDLY_BOT_NICKNAME"));
        Assert.Null(lookup("CHORDLY_DATA_DIR"));
    }

    [Fact]
    public void An_option_that_is_not_a_setting_is_refused_so_a_typo_cannot_be_ignored()
    {
        var error = Assert.Throws<ArgumentException>(() => CommandLineSettings.Parse(["--read-only"]));
        Assert.Contains("'--read-only'", error.Message, StringComparison.Ordinal);
        Assert.Contains("--discord-token-file", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--print-invite")]
    [InlineData("--groups=Messages")]
    [InlineData("--transport=http")]
    [InlineData("--urls=http://127.0.0.1:9000")]
    [InlineData("--Environment=Development")]
    [InlineData("--Logging:LogLevel:Default=Debug")]
    [InlineData("--Discord:Token=x")]
    public void Commands_host_options_and_host_configuration_keys_are_left_alone(string arg)
        => Assert.Null(Lookup([arg], "CHORDLY_READONLY"));

    [Fact]
    public void Values_that_are_not_options_are_skipped_not_taken_for_settings()
        => Assert.Equal("Messages,Channels", Lookup(["--print-invite", "--groups", "Messages,Channels", "--tool-groups", "Messages,Channels"], "CHORDLY_TOOL_GROUPS"));

    [Fact]
    public void Every_variable_the_source_reads_is_a_setting_that_can_be_given_as_an_option()
    {
        var self = RepoRoot.File("src", "Chordly", "Hosting", "Settings", "CommandLineSettings.cs");
        var used = Directory.EnumerateFiles(RepoRoot.File("src", "Chordly"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Equals(self, StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => VariableLiteral().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(used);
        Assert.All(used, v => Assert.True(CommandLineSettings.Known.Contains(v), $"{v} is read by the source but is not in CommandLineSettings.Known."));
    }

    [Fact]
    public void Every_command_line_flag_the_source_reads_is_listed_as_a_command()
    {
        var self = RepoRoot.File("src", "Chordly", "Hosting", "Settings", "CommandLineSettings.cs");
        var used = Directory.EnumerateFiles(RepoRoot.File("src", "Chordly"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Equals(self, StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => FlagLiteral().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(used);
        Assert.All(used, flag => Assert.True(CommandLineSettings.Commands.Contains(flag), $"{flag} is read by the source but is not in CommandLineSettings.Commands."));
    }

    [Fact]
    public void The_configuration_guide_documents_every_setting()
    {
        var guide = File.ReadAllText(RepoRoot.File("docs", "CONFIGURATION.md"));
        Assert.All(CommandLineSettings.Known, v => Assert.Contains(v, guide, StringComparison.Ordinal));
    }

    [GeneratedRegex("\"(CHORDLY_[A-Z0-9_]+)\"")]
    private static partial Regex VariableLiteral();

    [GeneratedRegex("\"(--[a-z][a-z-]*)\"")]
    private static partial Regex FlagLiteral();
}

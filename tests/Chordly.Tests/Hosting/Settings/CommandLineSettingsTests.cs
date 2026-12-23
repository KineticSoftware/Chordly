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
        => Assert.Contains($"Unknown option '{option}'", CommandLineSettings.Parse([option, "Messages"]).Problem, StringComparison.Ordinal);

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
        var problem = CommandLineSettings.Parse(["--read-only"]).Problem;

        Assert.Contains("'--read-only'", problem, StringComparison.Ordinal);
        Assert.Contains("--discord-token-file", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--readonly", "--read-only")]
    [InlineData("--persona-file", "--typo")]
    [InlineData("--tool-groups", "--raedonly=true")]
    [InlineData("--persona-file=", "--typo")]
    public void A_wrong_option_is_not_taken_as_the_value_of_the_option_before_it(string option, string wrong)
    {
        var line = CommandLineSettings.Parse([option, wrong]);

        Assert.Contains($"Unknown option '{wrong.Split('=')[0]}'", line.Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--discord-tokn", "SECRET")]
    [InlineData("--discord-tokn=SECRET")]
    [InlineData("--readonly", "true", "SECRET")]
    [InlineData("--doctor", "SECRET")]
    [InlineData("--doctor=SECRET")]
    [InlineData("SECRET")]
    [InlineData("-SECRET=1")]
    [InlineData("[suggest]", "SECRET")]
    public void A_problem_never_repeats_a_value(params string[] args)
    {
        var line = CommandLineSettings.Parse(args);

        Assert.NotNull(line.Problem);
        Assert.DoesNotContain("SECRET", line.Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("stray")]
    [InlineData("-x=1")]
    [InlineData("-abc")]
    [InlineData("/readonly")]
    [InlineData("--persona-file=a", "b")]
    [InlineData("--persona-file=", "-x=1")]
    [InlineData("--persona-file=", "stray")]
    [InlineData("--url=", "-x=1")]
    [InlineData("--persona-file", "", "stray")]
    [InlineData("--doctor", "-x=1")]
    [InlineData("--readonly=true", "-x=1")]
    public void An_argument_that_belongs_to_no_option_is_refused(params string[] args)
        => Assert.StartsWith("An argument belongs to no option", CommandLineSettings.Parse(args).Problem, StringComparison.Ordinal);

    [Fact]
    public void A_switch_given_twice_with_different_values_is_refused()
        => Assert.StartsWith("The command line could not be read.", CommandLineSettings.Parse(["--doctor", "true", "--doctor", "false"]).Problem, StringComparison.Ordinal);

    [Theory]
    [InlineData("@no-such-file")]
    [InlineData("-1")]
    [InlineData("-a=b")]
    [InlineData("")]
    [InlineData("two words")]
    public void A_value_is_taken_as_written(string value)
    {
        var line = CommandLineSettings.Parse(["--bot-nickname", value]);

        Assert.Null(line.Problem);
        Assert.Equal(value, line.Over(NoEnv)("CHORDLY_BOT_NICKNAME"));
    }

    [Fact]
    public void An_attached_empty_value_stays_empty()
    {
        var line = CommandLineSettings.Parse(["--bot-nickname=", "--url="]);

        Assert.Null(line.Problem);
        Assert.Equal(string.Empty, line.Over(NoEnv)("CHORDLY_BOT_NICKNAME"));
        Assert.Equal(string.Empty, line.Text("--url"));
    }

    // No directive is registered, so [diagram] and [suggest] do nothing: the library's own would print the arguments back.
    [Theory]
    [InlineData("[diagram]")]
    [InlineData("[suggest]")]
    public void A_directive_of_the_library_does_nothing(string directive)
    {
        var line = CommandLineSettings.Parse([directive, "--discord-token", "SECRET"]);

        Assert.Null(line.Problem);
        Assert.False(line.HelpRequested);
        Assert.Equal("SECRET", line.Over(NoEnv)("CHORDLY_DISCORD_TOKEN"));
    }

    [Fact]
    public void A_double_dash_on_its_own_is_ignored()
    {
        var line = CommandLineSettings.Parse(["--", "--readonly"]);

        Assert.Null(line.Problem);
        Assert.Equal("true", line.Over(NoEnv)("CHORDLY_READONLY"));
    }

    [Theory]
    [InlineData("--Discord:Preview=true")]
    [InlineData("--Discord:Preview", "true")]
    [InlineData("--urls", "http://127.0.0.1:9000")]
    [InlineData("--URLS=http://127.0.0.1:9000")]
    [InlineData("--contentRoot", ".")]
    [InlineData("--applicationName=x")]
    public void The_hosts_own_arguments_are_accepted_and_passed_on(params string[] args)
    {
        var line = CommandLineSettings.Parse(args);

        Assert.Null(line.Problem);
        Assert.Equal(args, line.HostArguments);
    }

    [Theory]
    [InlineData(true, "--version")]
    [InlineData(true, "--transport", "http", "--version")]
    [InlineData(true, "--version=true")]
    [InlineData(false, "--version=false")]
    [InlineData(false, "--transport", "http")]
    [InlineData(false)]
    public void A_switch_is_on_when_it_is_there_and_not_set_to_false(bool given, params string[] args)
        => Assert.Equal(given, CommandLineSettings.Parse(args).Has("--version"));

    [Theory]
    [InlineData("--doctor", "--doctor")]
    [InlineData("--healthcheck", "--transport", "http", "--healthcheck")]
    [InlineData("--client-config", "--client-config", "codex")]
    [InlineData("--client-config", "--client-config=codex")]
    [InlineData("--client-config", "--client-config")]
    public void A_command_is_recognised(string command, params string[] args)
        => Assert.True(CommandLineSettings.Parse(args).Has(command));

    [Theory]
    [InlineData("--healthcheck-later")]
    [InlineData("--client-configuration")]
    public void A_longer_name_is_not_the_command(string arg) => Assert.NotNull(CommandLineSettings.Parse([arg]).Problem);

    [Fact]
    public void The_values_of_a_command_option_are_kept_in_order()
    {
        var line = CommandLineSettings.Parse(["--groups", "Messages", "--transport=stdio", "--groups=Roles", "--transport", "http"]);

        Assert.Equal(["Messages", "Roles"], line.Values("--groups"));
        Assert.Equal("http", line.Text("--transport"));
        Assert.Null(line.Text("--url"));
        Assert.Empty(line.Values("--guild"));
    }

    [Theory]
    [InlineData("--transport")]
    [InlineData("--url", "--readonly")]
    public void A_launch_option_without_a_value_is_an_error_when_it_is_read(params string[] args)
    {
        var line = CommandLineSettings.Parse(args);

        Assert.Null(line.Problem);
        var error = Assert.Throws<ArgumentException>(() => line.Text(args[0]));
        Assert.Equal($"{args[0]} needs a value.", error.Message);
    }

    [Theory]
    [InlineData("--application-id")]
    [InlineData("--guild")]
    [InlineData("--groups")]
    public void An_invite_option_without_a_value_is_a_problem(string option)
        => Assert.Equal($"{option} needs a value.", CommandLineSettings.Parse(["--print-invite", option, "--commands"]).Problem);

    [Fact]
    public void The_invite_request_is_what_the_options_say()
    {
        var request = CommandLineSettings.Parse(
            ["--print-invite", "--application-id", "1", "--guild=2", "--groups", "Messages", "--include-optional", "--commands"]).InviteRequest();

        Assert.Equal(("1", "2", true, true), (request.ApplicationId, request.GuildId, request.IncludeOptional, request.Commands));
        Assert.Equal(["Messages"], request.Groups);
    }

    [Fact]
    public void The_invite_request_without_options_asks_for_the_plain_link()
    {
        var request = CommandLineSettings.Parse(["--print-invite"]).InviteRequest();

        Assert.Equal((null, null, false, false), (request.ApplicationId, request.GuildId, request.IncludeOptional, request.Commands));
        Assert.Empty(request.Groups);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("-?")]
    [InlineData("/?")]
    public void Help_can_be_asked_for(string arg)
    {
        Assert.True(CommandLineSettings.Parse(["--read-only", arg]).HelpRequested);
        Assert.False(CommandLineSettings.Parse(["--readonly"]).HelpRequested);
    }

    [Fact]
    public void Help_lists_every_command_and_setting_and_no_value()
    {
        using StringWriter output = new();

        CommandLineSettings.Parse(["--discord-token", "SECRET", "--help"]).WriteHelp(output);

        var help = output.ToString();
        Assert.All(CommandLineSettings.Commands, command => Assert.Contains(command, help, StringComparison.Ordinal));
        Assert.All(CommandLineSettings.Known.Keys, variable => Assert.Contains("--" + (variable == "CHORDLY_TRANSPORT" ? "transport" : variable["CHORDLY_".Length..].ToLowerInvariant().Replace('_', '-')), help, StringComparison.Ordinal));
        Assert.DoesNotContain("SECRET", help, StringComparison.Ordinal);
        Assert.DoesNotContain("[suggest]", help, StringComparison.Ordinal);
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
    {
        Assert.Null(CommandLineSettings.Parse([arg]).Problem);
        Assert.Null(Lookup([arg], "CHORDLY_READONLY"));
    }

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
        Assert.All(used, v => Assert.True(CommandLineSettings.Known.ContainsKey(v), $"{v} is read by the source but is not in CommandLineSettings.Known."));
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
        Assert.All(CommandLineSettings.Known.Keys, v => Assert.Contains(v, guide, StringComparison.Ordinal));
    }

    [GeneratedRegex("\"(CHORDLY_[A-Z0-9_]+)\"")]
    private static partial Regex VariableLiteral();

    [GeneratedRegex("\"(--[a-z][a-z-]*)\"")]
    private static partial Regex FlagLiteral();
}

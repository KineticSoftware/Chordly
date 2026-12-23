using System.Reflection;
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
    [InlineData(new[] { "--Discord:Preview=true" }, new[] { "--Discord:Preview=true" })]
    [InlineData(new[] { "--Discord:Preview", "true" }, new[] { "--Discord:Preview=true" })]
    [InlineData(new[] { "--urls", "http://127.0.0.1:9000" }, new[] { "--urls=http://127.0.0.1:9000" })]
    [InlineData(new[] { "--URLS=http://127.0.0.1:9000" }, new[] { "--URLS=http://127.0.0.1:9000" })]
    [InlineData(new[] { "--contentRoot", ".", "--applicationName=x" }, new[] { "--contentRoot=.", "--applicationName=x" })]
    [InlineData(new[] { "--readonly", "--transport", "http", "--Discord:Preview=true", "--doctor" }, new[] { "--Discord:Preview=true" })]
    [InlineData(new[] { "--", "--Discord:Tools:ReadOnly=true" }, new[] { "--Discord:Tools:ReadOnly=true" })]
    public void The_host_is_given_only_its_own_arguments_each_with_its_value(string[] args, string[] host)
    {
        var line = CommandLineSettings.Parse(args);

        Assert.Null(line.Problem);
        Assert.Equal(host, line.HostArguments);
    }

    [Theory]
    [InlineData("A --Section:Key setting needs a value.", "--Discord:Preview")]
    [InlineData("A --Section:Key setting needs a value.", "--Discord:Preview", "--readonly")]
    [InlineData("A --Section:Key setting needs a value.", "--discord-tokn:SECRET")]
    [InlineData("--urls needs a value.", "--urls", "--readonly")]
    public void A_host_argument_without_a_value_is_refused_not_dropped(string problem, params string[] args)
        => Assert.Equal(problem, CommandLineSettings.Parse(args).Problem);

    [Theory]
    [InlineData("--preview", "--preview:true")]
    [InlineData("--client-config", "--client-config:codex")]
    [InlineData("--discord-token", "--discord-token:SECRET")]
    [InlineData("--doctor", "--doctor:true")]
    public void A_colon_after_one_of_our_options_is_refused(string option, string arg)
        => Assert.Equal($"{option} takes its value after a space or '=', not ':'.", CommandLineSettings.Parse([arg]).Problem);

    [Theory]
    [InlineData("-h")]
    [InlineData("-?")]
    [InlineData("/h")]
    [InlineData("/?")]
    [InlineData("\"quoted\"")]
    [InlineData("[x]")]
    [InlineData(":x")]
    public void A_value_that_looks_like_something_else_is_still_the_value(string value)
    {
        foreach (var args in new string[][] { ["--data-dir", value], [$"--data-dir={value}"] })
        {
            var line = CommandLineSettings.Parse(args);

            Assert.Null(line.Problem);
            Assert.False(line.HelpRequested);
            Assert.Equal(value, line.Over(NoEnv)("CHORDLY_DATA_DIR"));
        }
    }

    [Theory]
    [InlineData(false, "--version", "false", "--version", "false")]
    [InlineData(false, "--version=true", "--version=false")]
    [InlineData(true, "--version=false", "--version")]
    [InlineData(true, "--version", "false", "--version", "true")]
    public void The_last_of_a_repeated_switch_wins(bool given, params string[] args)
    {
        var line = CommandLineSettings.Parse(args);

        Assert.Null(line.Problem);
        Assert.Equal(given, line.Has("--version"));
    }

    [Theory]
    [InlineData("--doctor", "--doctor=abc")]
    [InlineData("--version", "--version=")]
    [InlineData("--print-tool-permissions", "--print-tool-permissions=1")]
    [InlineData("--no-startup-check", "--no-startup-check=SECRET")]
    public void A_switch_with_a_value_that_is_not_true_or_false_is_refused_and_off(string option, string arg)
    {
        var line = CommandLineSettings.Parse([arg]);

        Assert.Equal($"{option} takes true or false.", line.Problem);
        Assert.False(line.Has(option));
    }

    [Theory]
    [InlineData("--discord-token SECRET")]
    [InlineData("--discord-tokenSECRET.SECRET.SECRET")]
    [InlineData("--discord-tokenSECRETSECRETSECRETSECRETSECRET")]
    [InlineData("--http-tokenSECRETSECRET1234")]
    [InlineData("--discord-tokenSECRETSECRET1234")]
    public void An_unknown_option_that_may_hold_a_token_is_not_named(string arg)
    {
        var problem = CommandLineSettings.Parse([arg]).Problem;

        Assert.StartsWith("An argument starts with -- but is not an option", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[--preview]")]
    [InlineData("[readonly]")]
    [InlineData("[diagram]")]
    [InlineData("[suggest]")]
    public void A_word_in_brackets_is_not_ignored(string word)
    {
        Assert.StartsWith("An argument belongs to no option", CommandLineSettings.Parse([word, "--print-invite"]).Problem, StringComparison.Ordinal);
        Assert.StartsWith("An argument belongs to no option", CommandLineSettings.Parse(["--Discord:Preview=true", word]).Problem, StringComparison.Ordinal);
    }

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
    [InlineData("--doctor", "-x=1")]
    [InlineData("--readonly=true", "-x=1")]
    public void An_argument_that_belongs_to_no_option_is_refused(params string[] args)
        => Assert.StartsWith("An argument belongs to no option", CommandLineSettings.Parse(args).Problem, StringComparison.Ordinal);

    [Theory]
    [InlineData("@no-such-file")]
    [InlineData("-1")]
    [InlineData("-a=b")]
    [InlineData("two words")]
    public void A_value_is_taken_as_written(string value)
    {
        var line = CommandLineSettings.Parse(["--bot-nickname", value]);

        Assert.Null(line.Problem);
        Assert.Equal(value, line.Over(NoEnv)("CHORDLY_BOT_NICKNAME"));
    }

    [Theory]
    [InlineData("--readonly", "--readonly=")]
    [InlineData("--readonly", "--readonly", "")]
    [InlineData("--preview", "--preview=")]
    [InlineData("--confirm-destructive", "--confirm-destructive", "  ")]
    [InlineData("--tool-groups", "--tool-groups=''")]
    [InlineData("--transport", "--transport=")]
    [InlineData("--url", "--url", "")]
    [InlineData("--groups", "--print-invite", "--groups=")]
    public void An_empty_value_is_refused_so_it_cannot_hide_the_variable(string option, params string[] args)
    {
        var line = CommandLineSettings.Parse(args);

        Assert.Equal($"{option} was given an empty value.", line.Problem);
    }

    [Theory]
    [InlineData("--urls needs a value.", "--urls=")]
    [InlineData("A --Section:Key setting needs a value.", "--Discord:Preview=")]
    [InlineData("A --Section:Key setting needs a value.", "--Discord:Tools:ReadOnly", "")]
    public void An_empty_host_value_is_refused_too(string problem, params string[] args)
        => Assert.Equal(problem, CommandLineSettings.Parse(args).Problem);

    [Theory]
    [InlineData("CHORDLY_READONLY", "--Discord:Tools:ReadOnly=true", "true")]
    [InlineData("CHORDLY_READONLY", "--discord:tools:readonly=true", "true")]
    [InlineData("CHORDLY_DISCORD_TOKEN", "--Discord:Token=x", "x")]
    [InlineData("CHORDLY_DISCORD_TOKEN_FILE", "--Discord:Token=x", null)]
    [InlineData("CHORDLY_HTTP_TOKEN_FILE", "--Discord:Http:Token=x", null)]
    [InlineData("CHORDLY_HTTP_URL", "--urls=http://127.0.0.1:9000", "http://127.0.0.1:9000")]
    public void A_setting_in_the_hosts_own_form_on_the_command_line_wins_over_the_variable(string variable, string arg, string? expected)
    {
        static string? Env(string name) => "from-environment";

        var lookup = CommandLineSettings.Parse([arg]).Over(Env);

        Assert.Equal(expected, lookup(variable));
        Assert.Equal("from-environment", lookup("CHORDLY_PERSONA_FILE"));
    }

    [Theory]
    [InlineData("CHORDLY_READONLY", "--Discord:Tools:ReadOnlyNot=true")]
    [InlineData("CHORDLY_READONLY", "--Discord:Tools=true")]
    [InlineData("CHORDLY_READONLY", "--Discord:Tools:ReadOnly:0=false")]
    [InlineData("CHORDLY_TOOL_GROUPS", "--Discord:Tools:Groups:0=server")]
    [InlineData("CHORDLY_ALLOWED_GUILD_IDS", "--Discord:AllowedGuildIds:0=1")]
    [InlineData("CHORDLY_DIRECT_MESSAGES", "--Discord:DirectMessages:0=true")]
    [InlineData("CHORDLY_HTTP_ALLOWED_HOSTS", "--Discord:Http:AllowedHosts:0=x")]
    [InlineData("CHORDLY_HTTP_URL", "--urls:0=http://0.0.0.0:1")]
    public void Another_key_even_one_below_it_leaves_the_variable_alone(string variable, string arg)
    {
        static string? Env(string name) => "from-environment";

        Assert.Equal("from-environment", CommandLineSettings.Parse([arg]).Over(Env)(variable));
    }

    [Fact]
    public void Our_option_still_wins_over_the_same_setting_in_the_hosts_form()
        => Assert.Equal("false", Lookup(["--readonly=false", "--Discord:Tools:ReadOnly=true"], "CHORDLY_READONLY"));

    [Fact]
    public void A_host_value_is_the_last_one_given_whatever_its_case()
    {
        var line = CommandLineSettings.Parse(["--urls=a", "--URLS", "b", "--environment=c"]);

        Assert.Equal("b", line.HostValue("urls"));
        Assert.Null(line.HostValue("url"));
        Assert.Null(line.HostValue("contentRoot"));
    }

    [Fact]
    public void Every_setting_but_the_transport_has_the_key_it_stands_for()
        => Assert.Equal(
            CommandLineSettings.Known.Keys.Where(static v => v != "CHORDLY_TRANSPORT").Order(StringComparer.Ordinal),
            ConfigurationExtensions.Keys.Keys.Order(StringComparer.Ordinal));

    [Fact]
    public void A_mistyped_token_option_is_still_named()
        => Assert.Contains("'--discord-tokens'", CommandLineSettings.Parse(["--discord-tokens"]).Problem, StringComparison.Ordinal);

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
    public void Every_option_name_is_declared_once_and_listed_as_a_command()
    {
        var self = RepoRoot.File("src", "Chordly", "Hosting", "Settings", "CommandLineSettings.cs");
        var elsewhere = Directory.EnumerateFiles(RepoRoot.File("src", "Chordly"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Equals(self, StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => FlagLiteral().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value));
        var declared = typeof(CommandLineSettings).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!);

        Assert.Empty(elsewhere);
        Assert.Equal(declared.Order(StringComparer.Ordinal), CommandLineSettings.Commands.Order(StringComparer.Ordinal));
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

using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Invites;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;

namespace Chordly.Tests.Configuration;

public class SecretFilesTests
{
    private const string Secret = "super-secret-value-0123456789";

    private static Func<string, string?> Env(params (string Name, string Value)[] values)
        => name => values.FirstOrDefault(v => v.Name == name).Value;

    private static Func<string, string> Files(params (string Path, string Content)[] files)
        => path => files.FirstOrDefault(f => f.Path == path) is { Path: not null } f
            ? f.Content
            : throw new FileNotFoundException($"Could not find file '{path}'.");

    [Fact]
    public void A_plain_variable_is_used_as_before()
        => Assert.Equal(Secret, SecretFiles.Read("CHORDLY_DISCORD_TOKEN", Env(("CHORDLY_DISCORD_TOKEN", Secret))));

    [Theory]
    [InlineData(Secret)]
    [InlineData(Secret + "\n")]
    [InlineData(Secret + "\r\n")]
    [InlineData("  " + Secret + "  \n")]
    [InlineData("\"" + Secret + "\"\n")]
    public void The_file_is_read_and_trimmed(string content)
        => Assert.Equal(Secret, SecretFiles.Read("CHORDLY_DISCORD_TOKEN", Env(("CHORDLY_DISCORD_TOKEN_FILE", "/run/secrets/t")), Files(("/run/secrets/t", content))));

    [Fact]
    public void Neither_setting_gives_nothing_and_no_problem()
    {
        Assert.Null(SecretFiles.Read("CHORDLY_DISCORD_TOKEN", Env()));
        Assert.Null(SecretFiles.Problem(Env()));
    }

    [Fact]
    public void Setting_both_the_variable_and_the_file_is_an_error()
    {
        var env = Env(("CHORDLY_DISCORD_TOKEN", Secret), ("CHORDLY_DISCORD_TOKEN_FILE", "/run/secrets/t"));

        Assert.Null(SecretFiles.Read("CHORDLY_DISCORD_TOKEN", env, Files(("/run/secrets/t", Secret))));
        var problem = SecretFiles.Problem(env, Files(("/run/secrets/t", Secret)));
        Assert.Contains("CHORDLY_DISCORD_TOKEN or CHORDLY_DISCORD_TOKEN_FILE", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_file_names_the_variable_and_path()
    {
        var problem = SecretFiles.Problem(Env(("CHORDLY_HTTP_TOKEN_FILE", "/run/secrets/missing")), Files());

        Assert.Contains("CHORDLY_HTTP_TOKEN_FILE", problem, StringComparison.Ordinal);
        Assert.Contains("/run/secrets/missing", problem, StringComparison.Ordinal);
        Assert.Contains("cannot be read", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CHORDLY_DISCORD_TOKEN")]
    [InlineData("CHORDLY_HTTP_TOKEN")]
    public void A_token_given_where_its_file_belongs_is_not_repeated(string variable)
    {
        var problem = SecretFiles.Problem(Env((variable + "_FILE", Secret)), Files());

        Assert.Contains(variable + "_FILE points to a file that cannot be read (the path is not shown", problem, StringComparison.Ordinal);
        Assert.Contains("use " + variable + ".", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_path_is_shown_when_it_is_short_whole_or_a_file_that_is_here()
    {
        const string Bot = "CHORDLY_DISCORD_TOKEN", Http = "CHORDLY_HTTP_TOKEN";
        Assert.True(SecretFiles.CanShow(Bot, "token.txt"));
        Assert.True(SecretFiles.CanShow(Http, Path.Combine(Path.GetTempPath(), "no-such-long-file-name")));
        Assert.False(SecretFiles.CanShow(Bot, "a-long-name-that-is-not-here"));
        Assert.True(SecretFiles.CanShow(Bot, "secrets/not-here-yet.txt"));
        Assert.True(SecretFiles.CanShow(Bot, "secrets\\not-here-yet.txt"));

        // An HTTP token in base64 can hold a slash.
        Assert.False(SecretFiles.CanShow(Http, "c2VjcmV0/dG9rZW4+dmFsdWU="));

        var here = "chordly-secret-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(here, string.Empty);
        try
        {
            Assert.Contains($"'{here}', which is empty", SecretFiles.Problem(Env(("CHORDLY_DISCORD_TOKEN_FILE", here))), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(here);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n")]
    public void An_empty_file_is_an_error(string content)
        => Assert.Contains("is empty", SecretFiles.Problem(Env(("CHORDLY_DISCORD_TOKEN_FILE", "/t")), Files(("/t", content))), StringComparison.Ordinal);

    [Fact]
    public void A_path_the_system_rejects_is_a_problem_not_a_crash()
    {
        var problem = SecretFiles.Problem(Env(("CHORDLY_DISCORD_TOKEN_FILE", "bad\0path")));
        Assert.Contains("CHORDLY_DISCORD_TOKEN_FILE", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_real_file_on_disk_is_read()
    {
        var path = Path.Combine(Path.GetTempPath(), "chordly-secret-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, Secret + "\n");
        try
        {
            Assert.Equal(Secret, SecretFiles.Read("CHORDLY_DISCORD_TOKEN", Env(("CHORDLY_DISCORD_TOKEN_FILE", path))));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Both_tokens_reach_the_configuration_from_files()
    {
        var config = new ConfigurationBuilder()
            .AddDiscordEnvironmentAliases(
                Env(("CHORDLY_DISCORD_TOKEN_FILE", "/a"), ("CHORDLY_HTTP_TOKEN_FILE", "/b")),
                Files(("/a", "bot-token-value\n"), ("/b", "http-token-value-123456\n")))
            .Build();

        Assert.Equal("bot-token-value", config["Discord:Token"]);
        Assert.Equal("http-token-value-123456", config["Discord:Http:Token"]);
    }

    [Fact]
    public void An_unreadable_file_leaves_the_key_unset_so_the_pre_start_check_reports_it()
    {
        var env = Env(("CHORDLY_DISCORD_TOKEN_FILE", "/missing"));
        var config = new ConfigurationBuilder().AddDiscordEnvironmentAliases(env, Files()).Build();

        Assert.Null(config["Discord:Token"]);
        Assert.NotNull(SecretFiles.Problem(env, Files()));
    }

    [Fact]
    public void The_invite_command_reads_the_token_from_a_file()
    {
        using StringWriter output = new(), error = new();
        var path = Path.Combine(Path.GetTempPath(), "chordly-secret-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, FakeDiscordHandler.Token + "\n");
        try
        {
            var exit = InviteCommand.Run(new(null, null, ["Messages"], false, false), name => name == "CHORDLY_DISCORD_TOKEN_FILE" ? path : null, output, error);

            Assert.Equal(0, exit);
            Assert.Contains("discord.com/oauth2/authorize", output.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_invite_command_reports_an_unreadable_secret_file()
    {
        using StringWriter output = new(), error = new();

        var exit = InviteCommand.Run(new(null, null, [], false, false), name => name == "CHORDLY_DISCORD_TOKEN_FILE" ? "/nope/missing" : null, output, error);

        Assert.Equal(2, exit);
        Assert.Contains("CHORDLY_DISCORD_TOKEN_FILE", error.ToString(), StringComparison.Ordinal);
    }
}

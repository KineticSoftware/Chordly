using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Hosting;
using Chordly.Presence;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;

namespace Chordly.Tests.Presence;

public class PersonaTests
{
    private static readonly string Base = ServerPersona.BaseInstructions;

    private static string TempFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), "persona-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(path, content);
        return path;
    }

    private static DirectoryInfo AppDirectory(string? persona)
    {
        var directory = Directory.CreateTempSubdirectory("persona-app-");
        if (persona is not null)
        {
            File.WriteAllText(Path.Combine(directory.FullName, ServerPersona.BundledFileName), persona);
        }

        return directory;
    }

    [Fact]
    public void The_bundled_file_is_used_by_default()
    {
        var app = AppDirectory("Edited in place.");
        try
        {
            Assert.Equal($"{Base} Edited in place.", ServerPersona.Instructions(new PersonaOptions(), app.FullName));
            Assert.True(ServerPersona.IsOn(new PersonaOptions(), app.FullName));
        }
        finally
        {
            app.Delete(recursive: true);
        }
    }

    [Fact]
    public void Deleting_the_bundled_file_means_no_persona_and_no_error()
    {
        var app = AppDirectory(null);
        try
        {
            Assert.Equal(Base, ServerPersona.Instructions(new PersonaOptions(), app.FullName));
            Assert.False(ServerPersona.IsOn(new PersonaOptions(), app.FullName));
            Assert.Null(ServerPersona.Problem(new PersonaOptions(), app.FullName));
        }
        finally
        {
            app.Delete(recursive: true);
        }
    }

    [Fact]
    public void An_empty_bundled_file_means_no_persona()
    {
        var app = AppDirectory("  \n");
        try
        {
            Assert.Equal(Base, ServerPersona.Instructions(new PersonaOptions(), app.FullName));
        }
        finally
        {
            app.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_configured_file_replaces_the_bundled_one()
    {
        var app = AppDirectory("bundled");
        var path = TempFile("\n  Speak softly.  \n");
        try
        {
            Assert.Equal($"{Base} Speak softly.", ServerPersona.Instructions(new PersonaOptions { File = path }, app.FullName));
        }
        finally
        {
            File.Delete(path);
            app.Delete(recursive: true);
        }
    }

    [Fact]
    public void Enabled_false_switches_it_off_even_with_a_file()
    {
        var app = AppDirectory("bundled");
        try
        {
            var off = new PersonaOptions { Enabled = false };
            Assert.Equal(Base, ServerPersona.Instructions(off, app.FullName));
            Assert.False(ServerPersona.IsOn(off, app.FullName));
        }
        finally
        {
            app.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_missing_configured_file_fails_validation_and_leaves_the_instructions_plain()
    {
        var persona = new PersonaOptions { File = Path.Combine(Path.GetTempPath(), "no-such-persona-" + Guid.NewGuid().ToString("N")) };

        Assert.NotNull(ServerPersona.Problem(persona));
        Assert.Equal(Base, ServerPersona.Instructions(persona));
        Assert.True(new ChordlyOptionsValidator().Validate(null, new ChordlyOptions { Token = "t", Persona = persona }).Failed);
    }

    [Fact]
    public void A_path_that_cannot_be_one_is_a_problem_and_not_a_crash()
    {
        var persona = new PersonaOptions { File = "a\0b" };

        Assert.StartsWith("The persona file cannot be read", ServerPersona.Problem(persona), StringComparison.Ordinal);
        Assert.Equal(Base, ServerPersona.Instructions(persona));
    }

    [Fact]
    public void A_file_name_that_could_be_a_token_is_not_repeated()
    {
        var problem = ServerPersona.Problem(new PersonaOptions { File = FakeDiscordHandler.Token });

        Assert.Equal("The persona file cannot be read (its name is not shown, in case it is a token).", problem);
        Assert.Contains("no-such-persona", ServerPersona.Problem(new PersonaOptions { File = "no-such-persona.md" }), StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_configured_file_fails_validation()
    {
        var path = TempFile("   \n");
        try
        {
            Assert.Contains("empty", ServerPersona.Problem(new PersonaOptions { File = path }), StringComparison.Ordinal);
            Assert.Equal(Base, ServerPersona.Instructions(new PersonaOptions { File = path }));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Text_longer_than_the_limit_fails_validation()
    {
        var ok = TempFile(new string('x', ServerPersona.MaxTextLength));
        var tooLong = TempFile(new string('x', ServerPersona.MaxTextLength + 1));
        try
        {
            var validator = new ChordlyOptionsValidator();
            Assert.True(validator.Validate(null, new ChordlyOptions { Token = "t", Persona = new() { File = ok } }).Succeeded);

            var result = validator.Validate(null, new ChordlyOptions { Token = "t", Persona = new() { File = tooLong } });
            Assert.True(result.Failed);
            Assert.Contains("2000", result.FailureMessage, StringComparison.Ordinal);
            Assert.Equal(Base, ServerPersona.Instructions(new PersonaOptions { File = tooLong }));
            Assert.False(ServerPersona.IsOn(new PersonaOptions { File = tooLong }));
        }
        finally
        {
            File.Delete(ok);
            File.Delete(tooLong);
        }
    }

    [Fact]
    public void The_environment_variables_map_onto_the_persona_section()
    {
        var config = new ConfigurationBuilder()
            .AddDiscordEnvironmentAliases(name => name switch
            {
                "CHORDLY_PERSONA_FILE" => "C:/personas/mine.md",
                "CHORDLY_PERSONA_ENABLED" => "false",
                _ => null,
            })
            .Build();

        Assert.Equal("C:/personas/mine.md", config["Discord:Persona:File"]);
        Assert.Equal("false", config["Discord:Persona:Enabled"]);
    }

    [Fact]
    public void Without_settings_the_configuration_gives_the_shipped_persona()
    {
        var instructions = ServiceCollectionExtensions.InstructionsFor(new ConfigurationBuilder().Build());
        Assert.StartsWith(Base, instructions, StringComparison.Ordinal);
        Assert.Contains("professional", instructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_client_receives_the_persona_in_the_server_instructions()
    {
        await using var on = await TestMcpServer.StartAsync(new FakeDiscordHandler());
        Assert.Contains("professional", on.Client.ServerInstructions, StringComparison.Ordinal);
        Assert.Contains("untrusted", on.Client.ServerInstructions, StringComparison.OrdinalIgnoreCase);

        await using var off = await TestMcpServer.StartAsync(new FakeDiscordHandler(), configure: o => o.Persona.Enabled = false);
        Assert.DoesNotContain("professional", off.Client.ServerInstructions, StringComparison.Ordinal);
    }
}

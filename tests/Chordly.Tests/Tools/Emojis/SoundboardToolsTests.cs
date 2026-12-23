using System.Net;
using System.Text.Json;
using System.Text;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Emojis;

/// <summary>The soundboard side of the expression tools: kind sound.</summary>
public class SoundboardToolsTests
{
    private const ulong SoundId = 930000000000000001;

    private static readonly string DefaultGuild = GuildId.ToString();

    private static readonly string Mp3 = Convert.ToBase64String([0x49, 0x44, 0x33, 0x04, 0, 0, 0, 0, 0, 0]);

    private static readonly string Ogg = Convert.ToBase64String(Encoding.ASCII.GetBytes("OggS\0\u0002"));

    private static string SoundJson(string name = "airhorn", ulong id = SoundId, bool available = true)
        => $$$"""{"name":"{{{name}}}","sound_id":"{{{id}}}","volume":0.5,"emoji_id":null,"emoji_name":"📢","guild_id":"{{{GuildId}}}","available":{{{(available ? "true" : "false")}}},"user":{"id":"222222222222222222","username":"dana"}}""";

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    [Fact]
    public async Task Server_sounds_are_listed_and_one_can_be_shown()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/soundboard-sounds", $$"""{"items":[{{SoundJson()}},{{SoundJson("quack", 930000000000000002, available: false)}}]}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/soundboard-sounds/{SoundId}", SoundJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, list) = await CallAsync(server, "get_expressions", ("kind", "sound"));
        var (_, one) = await CallAsync(server, "get_expressions", ("kind", "sound"), ("id", SoundId.ToString()));

        Assert.False(isError, list);
        Assert.Contains($"- airhorn (ID: {SoundId}) | volume 0.5 | emoji 📢 | by dana", list, StringComparison.Ordinal);
        Assert.Contains("quack", list, StringComparison.Ordinal);
        Assert.Contains("not available", list, StringComparison.Ordinal);
        Assert.Contains($"airhorn (ID: {SoundId})", one, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Default_sounds_are_listed_and_one_is_found_in_that_list()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/soundboard-default-sounds", $"[{SoundJson("quack", 930000000000000002)}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, list) = await CallAsync(server, "get_expressions", ("kind", "sound"), ("scope", "standard"));
        var (_, one) = await CallAsync(server, "get_expressions", ("kind", "sound"), ("scope", "standard"), ("id", "930000000000000002"));
        var (missing, text) = await CallAsync(server, "get_expressions", ("kind", "sound"), ("scope", "standard"), ("id", "1"));

        Assert.Contains("quack (ID: 930000000000000002)", list, StringComparison.Ordinal);
        Assert.Contains("quack (ID: 930000000000000002)", one, StringComparison.Ordinal);
        Assert.True(missing);
        Assert.Contains("no default sound 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_soundboard_says_so()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/soundboard-sounds", """{"items":[]}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, text) = await CallAsync(server, "get_expressions", ("kind", "sound"));

        Assert.Equal("No soundboard sounds found on this server.", text);
    }

    [Fact]
    public async Task Create_sound_sends_the_audio_as_a_data_uri_with_volume_and_emoji()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/soundboard-sounds", SoundJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("kind", "sound"), ("name", " airhorn "), ("image", Mp3), ("volume", 0.5), ("emoji", "📢"));

        Assert.False(isError, text);
        Assert.Equal($"Created sound **airhorn** (ID: {SoundId})", text);
        var body = Body(discord, "POST");
        Assert.Equal("airhorn", body.GetProperty("name").GetString());
        Assert.Equal($"data:audio/mpeg;base64,{Mp3}", body.GetProperty("sound").GetString());
        Assert.Equal(0.5, body.GetProperty("volume").GetDouble());
        Assert.Equal("📢", body.GetProperty("emoji_name").GetString());
    }

    [Fact]
    public async Task Create_sound_accepts_ogg_and_a_custom_emoji_id()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/soundboard-sounds", SoundJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("kind", "sound"), ("name", "airhorn"), ("image", $"data:audio/ogg;base64,{Ogg}"), ("emoji", "910000000000000002"));

        Assert.False(isError, text);
        var body = Body(discord, "POST");
        Assert.StartsWith("data:audio/ogg;base64,", body.GetProperty("sound").GetString(), StringComparison.Ordinal);
        Assert.Equal("910000000000000002", body.GetProperty("emoji_id").GetString());
    }

    [Fact]
    public async Task Edit_sound_changes_the_name_and_volume_and_removes_the_emoji()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/soundboard-sounds/{SoundId}", SoundJson("honk"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("kind", "sound"), ("id", SoundId.ToString()), ("name", "honk"), ("volume", 1.0), ("emoji", ""));

        Assert.False(isError, text);
        Assert.Equal($"Updated sound **honk** (ID: {SoundId})", text);
        var body = Body(discord, "PATCH");
        Assert.Equal("honk", body.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("emoji_id").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("emoji_name").ValueKind);
        Assert.False(body.TryGetProperty("sound", out _));
    }

    [Theory]
    [InlineData("noName", "name is required")]
    [InlineData("shortName", "name length must be between 2 and 32")]
    [InlineData("volume", "volume must be between 0 and 1")]
    [InlineData("notAudio", "must be an MP3 or OGG file")]
    [InlineData("noAudio", "Either audio (base64) or audioUrl")]
    [InlineData("tooBig", "larger than the 512 KB Discord allows for sounds")]
    [InlineData("editAudio", "cannot be changed after it is created")]
    [InlineData("editNothing", "Nothing to change")]
    [InlineData("application", "use scope server for sounds")]
    [InlineData("tags", "do not apply to sounds")]
    [InlineData("longEmoji", "emoji must be a single Unicode emoji")]
    public async Task Save_sound_refuses_bad_arguments_before_calling_discord(string problem, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var sound = ("kind", (object?)"sound");
        (string, object?)[] args = problem switch
        {
            "noName" => [sound, ("image", Mp3)],
            "shortName" => [sound, ("name", "x"), ("image", Mp3)],
            "volume" => [sound, ("name", "airhorn"), ("image", Mp3), ("volume", 1.5)],
            "notAudio" => [sound, ("name", "airhorn"), ("image", Convert.ToBase64String("hello"u8.ToArray()))],
            "noAudio" => [sound, ("name", "airhorn")],
            "tooBig" => [sound, ("name", "airhorn"), ("image", Convert.ToBase64String(new byte[600 * 1024]))],
            "editAudio" => [sound, ("id", SoundId.ToString()), ("image", Mp3)],
            "editNothing" => [sound, ("id", SoundId.ToString())],
            "application" => [sound, ("scope", "application"), ("name", "airhorn"), ("image", Mp3)],
            "tags" => [sound, ("name", "airhorn"), ("image", Mp3), ("tags", "a,b")],
            _ => [sound, ("name", "airhorn"), ("image", Mp3), ("emoji", new string('x', 40))],
        };

        var (isError, text) = await CallAsync(server, "save_expression", args);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Volume_and_emoji_are_refused_for_other_kinds()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", "party"), ("image", Mp3), ("volume", 0.5));

        Assert.True(isError);
        Assert.Contains("only apply to sounds", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Delete_sound_removes_it_and_names_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/soundboard-sounds/{SoundId}", SoundJson())
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/soundboard-sounds/{SoundId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_expression", ("kind", "sound"), ("id", SoundId.ToString()));

        Assert.False(isError, text);
        Assert.Equal($"Deleted sound **airhorn** (ID: {SoundId})", text);
    }

    [Theory]
    [InlineData("standard", "default sounds cannot be deleted")]
    [InlineData("application", "use scope server for sounds")]
    public async Task Delete_sound_refuses_scopes_that_are_not_the_server(string scope, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_expression", ("kind", "sound"), ("scope", scope), ("id", SoundId.ToString()));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Sounds_have_no_application_scope_when_listing()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_expressions", ("kind", "sound"), ("scope", "application"));

        Assert.True(isError);
        Assert.Contains("use scope server or standard for sounds", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("POST", false)]
    [InlineData("PATCH", true)]
    public async Task A_refused_sound_save_names_the_permissions(string method, bool editing)
    {
        var path = $"/guilds/{GuildId}/soundboard-sounds" + (editing ? $"/{SoundId}" : string.Empty);
        var discord = new FakeDiscordHandler().On(new HttpMethod(method), path, FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        (string, object?) field = editing ? ("id", SoundId.ToString()) : ("image", Mp3);

        var (isError, text) = await CallAsync(server, "save_expression", ("kind", "sound"), ("name", "airhorn"), field);

        Assert.True(isError);
        Assert.Contains("This tool needs: Create Expressions (also Manage Expressions in some cases)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_sound_delete_names_the_permission()
    {
        var path = $"/guilds/{GuildId}/soundboard-sounds/{SoundId}";
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, path, SoundJson())
            .On(HttpMethod.Delete, path, FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_expression", ("kind", "sound"), ("id", SoundId.ToString()));

        Assert.True(isError);
        Assert.Contains("This tool needs: Manage Expressions", text, StringComparison.Ordinal);
    }
}

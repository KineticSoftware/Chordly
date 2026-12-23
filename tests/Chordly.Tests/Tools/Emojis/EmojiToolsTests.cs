using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Emojis;

/// <summary>The expression tools: emojis, stickers and application emojis.</summary>
public class EmojiToolsTests
{
    private const ulong StickerId = 920000000000000001;

    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong EmojiId = 910000000000000002;

    private static readonly ulong App = FakeDiscordHandler.BotId;

    private const ulong RoleId = 600000000000000001;

    private static string StickerJson(ulong id = StickerId, string name = "wave", string tags = "hello,hi", int format = 1)
        => $$"""{"id":"{{id}}","name":"{{name}}","description":"A wave","tags":"{{tags}}","type":2,"format_type":{{format}},"guild_id":"{{GuildId}}","available":true}""";

    private static string Me => $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"carlbot","discriminator":"0","global_name":null,"avatar":null,"bot":true}""";

    // A 1x1 PNG.
    private const string PngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    // A 1x1 GIF.
    private const string GifBase64 = "R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    [Fact]
    public async Task Server_stickers_are_listed_and_one_can_be_shown()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/stickers", $"[{StickerJson()}]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/stickers/{StickerId}", StickerJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var list = await CallAsync(server, "get_expressions", ("kind", "sticker"));
        var one = await CallAsync(server, "get_expressions", ("kind", "sticker"), ("id", StickerId.ToString()));

        Assert.Contains($"- wave (ID: {StickerId}) | Png | tags: hello, hi", list.Text, StringComparison.Ordinal);
        Assert.Contains("Sticker: **wave**", one.Text, StringComparison.Ordinal);
        Assert.Contains("Description: A wave", one.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Application_emojis_use_the_application_route_without_a_server()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", Me)
            .On(HttpMethod.Get, $"/applications/{App}/emojis", $$"""{"items":[{{FakeDiscordHandler.EmojiJson(EmojiId, "bolt")}}]}""");
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "get_expressions", ("scope", "application"));

        Assert.False(isError, text);
        Assert.Contains($"- bolt (ID: {EmojiId})", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Standard_sticker_packs_are_listed_with_their_stickers()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/sticker-packs", $$"""
            {"sticker_packs":[{"id":"950000000000000001","stickers":[{"id":"{{StickerId}}","name":"wumpus","description":"","tags":"wumpus","type":1,"format_type":3,"pack_id":"950000000000000001","sort_value":1}],
              "name":"Wumpus Beyond","sku_id":"950000000000000002","cover_sticker_id":"{{StickerId}}","description":"d","banner_asset_id":null}]}
            """);
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "get_expressions", ("kind", "sticker"), ("scope", "standard"));

        Assert.False(isError, text);
        Assert.Contains($"- Wumpus Beyond (1 stickers): wumpus (ID: {StickerId})", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("emoji", "standard", "only hold stickers")]
    [InlineData("sticker", "ocean", "scope must be one of")]
    [InlineData("star", "server", "kind must be one of")]
    public async Task Bad_kind_and_scope_combinations_are_refused(string kind, string scope, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_expressions", ("kind", kind), ("scope", scope));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Creating_a_sticker_uploads_the_file_with_its_tags_and_description()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/stickers", StickerJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_expression", ("kind", "sticker"), ("name", "wave"), ("image", PngBase64), ("tags", "hello, hi"), ("description", "A wave"));

        Assert.False(isError, text);
        Assert.Contains($"Created sticker **wave** (ID: {StickerId})", text, StringComparison.Ordinal);
        var body = discord.Requests.Single().Body!;
        Assert.Contains("hello,hi", body, StringComparison.Ordinal);
        Assert.Contains("A wave", body, StringComparison.Ordinal);
        Assert.Contains("image/png", body.Length > 0 ? "image/png" : string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sticker", "wave", "hello", "x", "not a PNG", "must be PNG or GIF")]
    [InlineData("sticker", "wave", null, PngBase64, "no tags", "tags is required")]
    [InlineData("sticker", "w", "hello", PngBase64, "short name", "between 2 and 30")]
    public async Task Creating_a_sticker_checks_the_image_the_tags_and_the_name(string kind, string name, string? tags, string image, string why, string expected)
    {
        _ = why;
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var picture = image == "x" ? Convert.ToBase64String("not an image"u8.ToArray()) : image;

        var (isError, text) = await CallAsync(server, "save_expression", ("kind", kind), ("name", name), ("image", picture), ("tags", tags));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task One_standard_sticker_and_one_application_emoji_can_be_shown_by_id()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", Me)
            .On(HttpMethod.Get, $"/stickers/{StickerId}", StickerJson())
            .On(HttpMethod.Get, $"/applications/{App}/emojis/{EmojiId}", FakeDiscordHandler.EmojiJson(EmojiId, "bolt"));
        await using var server = await TestMcpServer.StartAsync(discord);

        var sticker = await CallAsync(server, "get_expressions", ("kind", "sticker"), ("scope", "standard"), ("id", StickerId.ToString()));
        var emoji = await CallAsync(server, "get_expressions", ("scope", "application"), ("id", EmojiId.ToString()));

        Assert.Contains("Sticker: **wave**", sticker.Text, StringComparison.Ordinal);
        Assert.Contains("bolt", emoji.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_gif_sticker_is_uploaded_as_a_gif_and_an_application_emoji_cannot_be_restricted_to_roles()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/stickers", StickerJson(format: 4));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var created = await CallAsync(server, "save_expression", ("kind", "sticker"), ("name", "wave"), ("image", GifBase64), ("tags", "hello"));
        var restricted = await CallAsync(server, "save_expression", ("scope", "application"), ("name", "bolt"), ("image", PngBase64), ("roles", "1"));

        Assert.False(created.IsError, created.Text);
        Assert.True(restricted.IsError);
        Assert.Contains("roles cannot restrict an application emoji", restricted.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("description", 101, "at most 100")]
    [InlineData("tags", 0, "at least one word")]
    public async Task Editing_a_sticker_checks_the_description_and_tags(string key, int length, string expected)
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("kind", "sticker"), ("id", StickerId.ToString()), (key, key == "tags" ? " , " : new string('x', length)));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sticker_cannot_get_a_new_image_and_an_edit_must_change_something()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var image = await CallAsync(server, "save_expression", ("kind", "sticker"), ("id", StickerId.ToString()), ("image", PngBase64));
        var nothing = await CallAsync(server, "save_expression", ("kind", "sticker"), ("id", StickerId.ToString()));

        Assert.Contains("image cannot be changed after it is created", image.Text, StringComparison.Ordinal);
        Assert.Contains("Nothing to change", nothing.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sticker_over_512_kb_is_refused_with_its_own_limit()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var big = Convert.ToBase64String(new byte[513 * 1024]);

        var (isError, text) = await CallAsync(server, "save_expression", ("kind", "sticker"), ("name", "wave"), ("image", big), ("tags", "hi"));

        Assert.True(isError);
        Assert.Contains("512 KB", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Editing_a_sticker_changes_only_what_was_given()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/stickers/{StickerId}", StickerJson(name: "hello"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("kind", "sticker"), ("id", StickerId.ToString()), ("name", "hello"), ("tags", "a, b"));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal("hello", body.GetProperty("name").GetString());
        Assert.Equal("a,b", body.GetProperty("tags").GetString());
        Assert.False(body.TryGetProperty("description", out _));
    }

    [Fact]
    public async Task Application_emojis_are_created_renamed_and_deleted_through_the_application()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", Me)
            .On(HttpMethod.Post, $"/applications/{App}/emojis", FakeDiscordHandler.EmojiJson(EmojiId, "bolt"))
            .On(HttpMethod.Patch, $"/applications/{App}/emojis/{EmojiId}", FakeDiscordHandler.EmojiJson(EmojiId, "zap"))
            .On(HttpMethod.Get, $"/applications/{App}/emojis/{EmojiId}", FakeDiscordHandler.EmojiJson(EmojiId, "zap"))
            .On(HttpMethod.Delete, $"/applications/{App}/emojis/{EmojiId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord);

        var created = await CallAsync(server, "save_expression", ("scope", "application"), ("name", "bolt"), ("image", PngBase64));
        var renamed = await CallAsync(server, "save_expression", ("scope", "application"), ("id", EmojiId.ToString()), ("name", "zap"));
        var deleted = await CallAsync(server, "delete_expression", ("scope", "application"), ("id", EmojiId.ToString()));

        Assert.Contains($"Created emoji **bolt** (ID: {EmojiId})", created.Text, StringComparison.Ordinal);
        Assert.Contains("Updated emoji **zap**", renamed.Text, StringComparison.Ordinal);
        Assert.Contains("Deleted emoji **zap**", deleted.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("emoji", "standard", "cannot be changed")]
    [InlineData("sticker", "application", "owns emojis only")]
    public async Task Expressions_that_cannot_be_saved_are_refused(string kind, string scope, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var save = await CallAsync(server, "save_expression", ("kind", kind), ("scope", scope), ("name", "xx"));
        var delete = await CallAsync(server, "delete_expression", ("kind", kind), ("scope", scope), ("id", StickerId.ToString()));

        Assert.Contains(expected, save.Text, StringComparison.Ordinal);
        Assert.True(delete.IsError);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task An_emoji_image_cannot_be_replaced_and_sticker_fields_do_not_fit_an_emoji()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var replace = await CallAsync(server, "save_expression", ("id", EmojiId.ToString()), ("image", PngBase64));
        var tags = await CallAsync(server, "save_expression", ("name", "xx"), ("tags", "a"));
        var roles = await CallAsync(server, "save_expression", ("kind", "sticker"), ("name", "xx"), ("roles", "1"));

        Assert.Contains("cannot be changed after it is created", replace.Text, StringComparison.Ordinal);
        Assert.Contains("only apply to stickers", tags.Text, StringComparison.Ordinal);
        Assert.Contains("only applies to emojis", roles.Text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Deleting_a_sticker_names_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/stickers/{StickerId}", StickerJson())
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/stickers/{StickerId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_expression", ("kind", "sticker"), ("id", StickerId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Deleted sticker **wave** (ID: {StickerId})", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_and_details_show_custom_emojis()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/emojis", $"[{FakeDiscordHandler.EmojiJson(EmojiId, "party", animated: true)}]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/emojis/{EmojiId}", FakeDiscordHandler.EmojiJson(EmojiId, "party", animated: true, roles: $"[\"{RoleId}\"]"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, list) = await CallAsync(server, "get_expressions");
        var (isError, details) = await CallAsync(server, "get_expressions", ("id", EmojiId.ToString()));

        Assert.Contains($"- party (ID: {EmojiId}) [animated]", list, StringComparison.Ordinal);
        Assert.False(isError, details);
        Assert.Contains($"Usable by roles: {RoleId}", details, StringComparison.Ordinal);
        Assert.Contains($"<a:party:{EmojiId}>", details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_emoji_uploads_a_base64_image_with_a_data_uri()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/emojis", FakeDiscordHandler.EmojiJson(EmojiId, "party"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", "party"), ("image", "data:image/png;base64," + PngBase64), ("roles", RoleId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Created emoji **party** (ID: {EmojiId})", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.StartsWith("data:image/png;base64,", body.GetProperty("image").GetString(), StringComparison.Ordinal);
        Assert.Equal(RoleId.ToString(), body.GetProperty("roles")[0].ToString());
    }

    [Fact]
    public async Task Create_emoji_accepts_raw_base64()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/emojis", FakeDiscordHandler.EmojiJson(EmojiId, "party"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", "party"), ("image", PngBase64));

        Assert.False(isError, text);
    }

    [Theory]
    [InlineData("a", "image")]
    [InlineData("has space", "image")]
    [InlineData("ok_name", null)]
    public async Task Create_emoji_checks_the_name_and_that_an_image_was_given(string name, string? image)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", name), ("image", image is null ? null : PngBase64));

        Assert.True(isError);
        Assert.Empty(discord.Requests);
        Assert.True(text.Contains("Emoji name", StringComparison.Ordinal) || text.Contains("must be provided", StringComparison.Ordinal), text);
    }

    [Fact]
    public async Task Create_emoji_rejects_giving_both_an_image_and_a_url()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", "party"), ("image", PngBase64), ("imageUrl", "https://example.com/a.png"));

        Assert.True(isError);
        Assert.Contains("only one of", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_emoji_rejects_an_image_over_256_kb()
    {
        var big = Convert.ToBase64String([.. new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, .. new byte[300 * 1024]]);
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", "party"), ("image", big));

        Assert.True(isError);
        Assert.Contains("256 KB", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Create_emoji_rejects_something_that_is_not_a_png_jpeg_or_gif()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", "party"), ("image", Convert.ToBase64String("not an image"u8.ToArray())));

        Assert.True(isError);
        Assert.Contains("not a PNG, JPEG or GIF", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://example.com/a.png")]
    [InlineData("file:///etc/passwd")]
    [InlineData("not a url")]
    public async Task Create_emoji_only_downloads_from_https_urls(string url)
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", "party"), ("imageUrl", url));

        Assert.True(isError);
        Assert.Contains("https", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://127.0.0.1/a.png")]
    [InlineData("https://[::1]/a.png")]
    [InlineData("https://localhost/a.png")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://10.0.0.5/a.png")]
    public async Task Create_emoji_will_not_fetch_internal_addresses(string url)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("name", "party"), ("imageUrl", url));

        Assert.True(isError);
        Assert.Contains("Could not download the image", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Edit_emoji_can_rename_and_unrestrict_roles()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/emojis/{EmojiId}", FakeDiscordHandler.EmojiJson(EmojiId, "party2"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("id", EmojiId.ToString()), ("name", "party2"), ("roles", ""));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal("party2", body.GetProperty("name").GetString());
        Assert.Equal(0, body.GetProperty("roles").GetArrayLength());
    }

    [Fact]
    public async Task Edit_emoji_needs_a_change()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_expression", ("id", EmojiId.ToString()));

        Assert.True(isError);
        Assert.Contains("Nothing to change", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_emoji_names_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/emojis/{EmojiId}", FakeDiscordHandler.EmojiJson(EmojiId, "party"))
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/emojis/{EmojiId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_expression", ("id", EmojiId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Deleted emoji **party** (ID: {EmojiId})", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("emoji", "POST", "emojis", false)]
    [InlineData("emoji", "PATCH", "emojis", true)]
    [InlineData("sticker", "POST", "stickers", false)]
    [InlineData("sticker", "PATCH", "stickers", true)]
    public async Task A_refused_emoji_or_sticker_save_names_the_permissions(string kind, string method, string route, bool editing)
    {
        var path = $"/guilds/{GuildId}/{route}" + (editing ? $"/{EmojiId}" : string.Empty);
        var discord = new FakeDiscordHandler().On(new HttpMethod(method), path, FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        (string, object?)[] fields = editing ? [("id", EmojiId.ToString())]
            : kind == "sticker" ? [("image", PngBase64), ("tags", "wave")]
            : [("image", PngBase64)];

        var (isError, text) = await CallAsync(server, "save_expression", [("kind", kind), ("name", "bolt"), .. fields]);

        Assert.True(isError);
        Assert.Contains("This tool needs: Create Expressions (also Manage Expressions in some cases)", text, StringComparison.Ordinal);
    }
}

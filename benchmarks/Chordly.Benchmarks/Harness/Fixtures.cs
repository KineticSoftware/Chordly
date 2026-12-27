using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Chordly.Benchmarks.Harness;

/// <summary>Discord answers of a mid-sized server, built once and served as the same bytes on every request.</summary>
internal static class Fixtures
{
    public const ulong GuildId = 444444444444444444;
    public const ulong ChannelId = 333333333333333333;
    public const ulong BotId = 111111111111111111;
    public const ulong MessageId = 900000000000000000;
    public const ulong AuthorId = 222222222222222222;

    public const int Channels = 100;
    public const int Roles = 50;
    public const int Members = 100;
    public const int Messages = 100;
    public const int SearchHits = 25;

    /// <summary>A well-formed bot token that belongs to no one.</summary>
    public static string Token { get; } =
        Convert.ToBase64String(Encoding.UTF8.GetBytes(BotId.ToString(CultureInfo.InvariantCulture))).TrimEnd('=') + ".abcdef.0123456789012345678901234567";

    public static byte[] MessagePage { get; } = List(Messages, Message);

    public static byte[] SmallMessagePage { get; } = List(10, Message);

    public static byte[] OneMessage { get; } = Utf8(Message(0));

    public static byte[] ChannelList { get; } = List(Channels, static i => Channel(800000000000000000UL + (ulong)i, i % 10 == 0 ? 4 : 0, $"channel-{i}", Channels - i));

    public static byte[] OneChannel { get; } = Utf8(Channel(ChannelId, 0, "general", 1));

    public static byte[] RoleList { get; } = List(Roles, static i =>
        $$"""{"id":"{{700000000000000000 + i}}","name":"role {{i}}","color":255,"colors":{"primary_color":255,"secondary_color":null,"tertiary_color":null},"hoist":false,"position":{{i}},"permissions":"1071698660929","managed":false,"mentionable":true,"flags":0}""");

    /// <summary>After <see cref="RoleList"/>, which it holds.</summary>
    public static byte[] Guild { get; } = Utf8(
        $$"""{"id":"{{GuildId}}","name":"Test Server","icon":null,"splash":null,"discovery_splash":null,"owner_id":"{{AuthorId}}","afk_channel_id":null,"afk_timeout":300,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,"roles":{{Encoding.UTF8.GetString(RoleList)}},"emojis":[],"features":["COMMUNITY"],"mfa_level":0,"application_id":null,"system_channel_id":null,"system_channel_flags":0,"rules_channel_id":null,"vanity_url_code":null,"description":"A place to talk","banner":null,"premium_tier":2,"premium_subscription_count":7,"preferred_locale":"en-US","public_updates_channel_id":null,"nsfw_level":0,"premium_progress_bar_enabled":false,"stickers":[],"approximate_member_count":420,"safety_alerts_channel_id":null}""");

    public static byte[] User { get; } = Utf8($$"""{"id":"{{AuthorId}}","username":"alice","discriminator":"0","global_name":"Alice","avatar":null}""");

    public static byte[] MemberPage { get; } = List(Members, static i =>
        $$"""{"user":{"id":"{{200000000000000000 + i}}","username":"member{{i}}","discriminator":"0","global_name":"Member {{i}}","avatar":null,"bot":false},"nick":"nick {{i}}","roles":["700000000000000001","700000000000000002"],"joined_at":"2026-01-01T00:00:00.000000+00:00","deaf":false,"mute":false,"flags":0}""");

    public static byte[] SearchPage { get; } = Utf8(
        $$"""{"total_results":{{SearchHits}},"doing_deep_historical_index":false,"messages":[{{string.Join(',', Enumerable.Range(0, SearchHits).Select(static i => $"[{Message(i)}]"))}}]}""");

    /// <summary>The bot's application, with the message content intent on.</summary>
    public static byte[] Application { get; } = Utf8($$"""{"id":"{{BotId}}","name":"bench","description":"","bot_public":false,"bot_require_code_grant":false,"verify_key":"0","flags":524288}""");

    private static string Message(int i)
    {
        var content = $"message number {i}: the build is green again, see `dotnet test` output, and thanks for looking into it";
        var attachments = i % 5 == 0
            ? """[{"id":"5","filename":"cat.png","size":20480,"url":"https://cdn.example/cat.png","proxy_url":"https://cdn.example/cat.png","content_type":"image/png"}]"""
            : "[]";

        // IDs go down because Discord sends the newest first.
        return $$"""{"id":"{{MessageId - (ulong)i}}","channel_id":"{{ChannelId}}","author":{"id":"{{AuthorId}}","username":"alice","discriminator":"0","avatar":null},"content":{{JsonSerializer.Serialize(content)}},"timestamp":"2026-12-15T12:00:00.000000+00:00","edited_timestamp":null,"tts":false,"mention_everyone":false,"mentions":[],"mention_roles":[],"attachments":{{attachments}},"embeds":[],"pinned":false,"type":0}""";
    }

    private static string Channel(ulong id, int type, string name, int position)
        => $$"""{"id":"{{id}}","type":{{type}},"guild_id":"{{GuildId}}","name":"{{name}}","position":{{position}},"parent_id":null,"topic":"Talk about {{name}} here","nsfw":false,"rate_limit_per_user":0,"bitrate":64000,"user_limit":0,"permission_overwrites":[]}""";

    private static byte[] List(int count, Func<int, string> item) => Utf8("[" + string.Join(',', Enumerable.Range(0, count).Select(item)) + "]");

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
}

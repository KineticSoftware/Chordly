using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// One very large, made-up server, as large as Discord lets some of its parts become: 100,000 members with up to 30 roles each, 150
/// roles, 500 channels with up to 20 permission overwrites each, 500 emojis, 60 stickers, and messages by hundreds of authors that
/// run from two characters to 2,000, some with embeds, files, mentions, replies and reactions. The parts are in the other
/// <c>*Fixtures</c> classes. Everything follows from the number of the item, so every run and every build sees the same bytes. An
/// answer is built when it is first asked for, which is the call that checks a scenario before it is measured, and then kept.
/// </summary>
internal static class Fixtures
{
    public const ulong GuildId = 444444444444444444;
    public const ulong ChannelId = 333333333333333333;
    public const ulong BotId = 111111111111111111;
    public const ulong MessageId = 900000000000000000;
    public const ulong OwnerId = 222222222222222222;

    // What Discord allows at the highest boost level: 250 still and 250 animated emojis, and 60 stickers.
    public const int Emojis = 500;
    public const int Stickers = 60;

    // Leaves apostrophes, backticks and accents as they are; the default writes them as \u0060, which costs the reader extra.
    private static readonly JsonSerializerOptions s_plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A well-formed bot token that belongs to no one.</summary>
    public static string Token { get; } =
        Convert.ToBase64String(Encoding.UTF8.GetBytes(BotId.ToString(CultureInfo.InvariantCulture))).TrimEnd('=') + ".abcdef.0123456789012345678901234567";

    /// <summary>The server itself, which holds its roles, emojis and stickers.</summary>
    public static byte[] Guild { get; } = Utf8(
        $$"""{"id":"{{GuildId}}","name":"Test Server","icon":"{{Hash(1)}}","splash":null,"discovery_splash":null,"owner_id":"{{OwnerId}}","afk_channel_id":null,"afk_timeout":300,"verification_level":2,"default_message_notifications":1,"explicit_content_filter":2"""
        + $$""","roles":{{Encoding.UTF8.GetString(RoleFixtures.All)}},"emojis":[{{Join(0, Emojis, Emoji)}}],"stickers":[{{Join(0, Stickers, Sticker)}}]"""
        + $$""","features":["COMMUNITY","NEWS","DISCOVERABLE","ANIMATED_ICON","BANNER","ROLE_ICONS","VANITY_URL","MORE_EMOJI","MORE_STICKERS","MEMBER_PROFILES"],"mfa_level":1,"application_id":null,"system_channel_id":"{{ChannelId}}","rules_channel_id":"{{ChannelId}}","system_channel_flags":0"""
        + $$""","vanity_url_code":"test","description":"A place to talk","banner":null,"premium_tier":3,"premium_subscription_count":120,"preferred_locale":"en-US","public_updates_channel_id":"{{ChannelId}}","nsfw_level":0,"premium_progress_bar_enabled":true"""
        + $$""","max_members":500000,"max_video_channel_users":25,"max_stage_video_channel_users":300,"approximate_member_count":{{MemberFixtures.Total}},"approximate_presence_count":21500,"safety_alerts_channel_id":null}""");

    public static byte[] Owner { get; } = Utf8($$"""{"id":"{{OwnerId}}","username":"alice","discriminator":"0","global_name":"Alice","avatar":null}""");

    /// <summary>The bot's application, with the message content intent on.</summary>
    public static byte[] Application { get; } = Utf8($$"""{"id":"{{BotId}}","name":"bench","description":"","bot_public":false,"bot_require_code_grant":false,"verify_key":"0","flags":524288}""");

    /// <summary>A number that looks random but is always the same for the same item.</summary>
    /// <param name="item">The number of the item.</param>
    /// <param name="what">Tells apart the choices made for one item.</param>
    /// <param name="bound">The result is below this.</param>
    /// <returns>A number from 0 up to, not including, <paramref name="bound"/>.</returns>
    public static int Pick(int item, int what, int bound) => (int)(Mix(((ulong)(uint)item << 32) | (uint)what) % (ulong)bound);

    /// <summary>A picture's name as Discord gives it: 32 hexadecimal digits.</summary>
    /// <param name="item">The number of the item the picture belongs to.</param>
    /// <returns>The name.</returns>
    public static string Hash(int item) => $"{Mix((ulong)item):x16}{Mix(~(ulong)item):x16}";

    /// <summary>Text as a JSON string, quotes included.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The JSON.</returns>
    public static string Json(string text) => JsonSerializer.Serialize(text, s_plain);

    /// <summary>Items as the inside of a JSON array.</summary>
    /// <param name="start">The number of the first item.</param>
    /// <param name="count">How many items.</param>
    /// <param name="item">Gives the JSON of one item.</param>
    /// <returns>The JSON, without the brackets.</returns>
    public static string Join(int start, int count, Func<int, string> item) => string.Join(',', Enumerable.Range(start, count).Select(item));

    public static byte[] List(int start, int count, Func<int, string> item) => Utf8($"[{Join(start, count, item)}]");

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static string Emoji(int i)
        => $$"""{"id":"{{750000000000000000 + (ulong)i * 1_000_003}}","name":"emoji_{{i}}","roles":[],"require_colons":true,"managed":false,"animated":{{(i >= Emojis / 2 ? "true" : "false")}},"available":true}""";

    private static string Sticker(int i)
        => $$"""{"id":"{{760000000000000000 + (ulong)i * 1_000_003}}","name":"sticker {{i}}","tags":"wave","type":2,"format_type":1,"description":"Sticker number {{i}}","asset":"","available":true,"guild_id":"{{GuildId}}"}""";

    /// <summary>The last step of SplitMix64: spreads neighbouring numbers over the whole range.</summary>
    private static ulong Mix(ulong value)
    {
        value += 0x9E3779B97F4A7C15;
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EB;
        return value ^ (value >> 31);
    }
}

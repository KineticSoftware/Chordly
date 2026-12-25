using System.Globalization;
using Chordly.Common;
using ModelContextProtocol;

namespace Chordly.Tests.Common;

/// <summary>A typed ID must read exactly like the number it wraps, because it goes into messages and request routes.</summary>
public sealed class SnowflakeTests
{
    private const ulong Number = 1234567890123456789;

    private const string Digits = "1234567890123456789";

    [Fact]
    public void It_reads_as_its_digits_alone()
    {
        var id = new Snowflake<GuildKind>(Number);

        Assert.Equal(Digits, id.ToString());
        Assert.Equal(Digits, id.ToString(CultureInfo.InvariantCulture));
        Assert.Equal($"<{Digits}>", $"<{id}>");
        Assert.Equal($"<{Digits}>", string.Create(CultureInfo.InvariantCulture, $"<{id}>"));
        Assert.Equal(Digits, "" + id);
    }

    [Fact]
    public void An_optional_one_reads_the_same_and_a_missing_one_as_nothing()
    {
        Snowflake<ChannelKind>? given = new Snowflake<ChannelKind>(Number);
        Snowflake<ChannelKind>? missing = null;

        Assert.Equal($"<{Digits}>", $"<{given}>");
        Assert.Equal("<>", $"<{missing}>");
    }

    [Fact]
    public void A_request_route_formats_it_as_it_formats_a_number()
    {
        var id = new Snowflake<ChannelKind>(Number);
        FormattableString route = $"/channels/{id}/messages";

        Assert.Equal($"/channels/{Digits}/messages", FormattableString.Invariant(route));
    }

    [Fact]
    public void It_writes_into_a_buffer_and_says_when_it_does_not_fit()
    {
        var id = new Snowflake<UserKind>(Number);
        Span<char> buffer = stackalloc char[20];

        Assert.True(id.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture));
        Assert.Equal(Digits, buffer[..written].ToString());
        Assert.False(id.TryFormat(buffer[..3], out _, default, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Two_of_a_kind_with_the_same_number_are_equal()
    {
        Assert.Equal(new Snowflake<RoleKind>(Number), new Snowflake<RoleKind>(Number));
        Assert.NotEqual(new Snowflake<RoleKind>(Number), new Snowflake<RoleKind>(1));
        Assert.False(new Snowflake<RoleKind>(Number).Equals((object)new Snowflake<UserKind>(Number)));
    }

    [Fact]
    public void Required_text_becomes_the_ID_or_names_the_parameter()
    {
        Assert.Equal(Number, Snowflake<MessageKind>.Require(Digits, "messageId").Value);
        Assert.Equal(Number, Snowflake<MessageKind>.Require(Digits.AsSpan(), "messageId").Value);
        Assert.Equal("messageId is required.", Assert.Throws<McpException>(() => Snowflake<MessageKind>.Require(" ", "messageId")).Message);
        Assert.Equal(
            "messageId must be a Discord ID (digits only), got 'abc'.",
            Assert.Throws<McpException>(() => Snowflake<MessageKind>.Require("abc".AsSpan(), "messageId")).Message);
    }

    [Fact]
    public void Optional_text_is_nothing_when_blank()
    {
        Assert.Null(Snowflake<MessageKind>.Optional(null, "messageId"));
        Assert.Null(Snowflake<MessageKind>.Optional(" ", "messageId"));
        Assert.Equal(Number, Snowflake<MessageKind>.Optional(Digits, "messageId")?.Value);
        Assert.Throws<McpException>(() => Snowflake<MessageKind>.Optional("abc", "messageId"));
    }
}

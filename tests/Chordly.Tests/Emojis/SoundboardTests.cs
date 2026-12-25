using System.Text.Json.Nodes;
using Chordly.Emojis;
using ModelContextProtocol;

namespace Chordly.Tests.Emojis;

/// <summary>The fields and audio of a soundboard sound.</summary>
public class SoundboardTests
{
    [Fact]
    public void Only_the_fields_given_are_sent_and_an_empty_emoji_clears_both()
    {
        Assert.Equal("{}", Soundboard.Fields(null, null, null).ToJsonString());
        Assert.Equal("""{"name":"boo","volume":0.5,"emoji_id":null,"emoji_name":null}""", Soundboard.Fields(" boo ", 0.5, " ").ToJsonString());
        Assert.Equal("""{"emoji_id":"940000000000000005"}""", Soundboard.Fields(null, null, "940000000000000005").ToJsonString());
    }

    [Theory]
    [InlineData("OggS", "data:audio/ogg;base64,")]
    [InlineData("ID3x", "data:audio/mpeg;base64,")]
    public void The_audio_type_comes_from_its_first_bytes(string start, string expected)
        => Assert.StartsWith(expected, Soundboard.DataUri(System.Text.Encoding.ASCII.GetBytes(start)), StringComparison.Ordinal);

    [Fact]
    public void Other_audio_and_an_unknown_default_sound_are_refused()
    {
        var sounds = JsonNode.Parse("""[{"sound_id":"5","name":"boo"}]""")!.AsArray();

        Assert.Equal("boo", (string?)Soundboard.Default(sounds, new(5))["name"]);
        Assert.Equal("Discord has no default sound 6.", Assert.Throws<McpException>(() => Soundboard.Default(sounds, new(6))).Message);
        Assert.Throws<McpException>(() => Soundboard.DataUri([1, 2, 3, 4]));
    }
}

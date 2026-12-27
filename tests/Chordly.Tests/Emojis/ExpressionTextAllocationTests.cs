using Chordly.Tests.Support;

namespace Chordly.Tests.Emojis;

/// <summary>Allocation budget for the sound list (R-071).</summary>
public class ExpressionTextAllocationTests
{
    [Fact]
    public void A_list_of_sounds_costs_little_more_than_the_text_and_the_values_it_reads()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => $$"""{"name":"sound {{i}}","sound_id":"{{700000000000000000 + i}}","volume":0.5,"emoji_name":"x"}""")) + "]";
        var sounds = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsArray();
        var text = Chordly.Emojis.ExpressionText.Sounds("soundboard sounds", sounds);

        var bytes = AllocationMeter.PerCall(() => Chordly.Emojis.ExpressionText.Sounds("soundboard sounds", sounds), 50);

        // Besides the final string: the array copy of the sounds and a string for each value read from the JSON.
        Assert.True(bytes <= (text.Length * 2) + 20_000, $"Sounds(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }
}

using Chordly.Tests.Support;

namespace Chordly.Tests.Emojis;

/// <summary>Allocation budget for a sound upload (R-071).</summary>
public class SoundboardAllocationTests
{
    [Fact]
    public void A_sound_upload_builds_its_data_uri_once()
    {
        var audio = new byte[300 * 1024];
        "OggS"u8.CopyTo(audio);
        var length = Chordly.Emojis.Soundboard.DataUri(audio).Length;

        var bytes = AllocationMeter.PerCall(() => Chordly.Emojis.Soundboard.DataUri(audio), 5);

        Assert.True(bytes <= (length * 2) + 1_000, $"DataUri allocated {bytes} bytes for {length * 2} bytes of text");
    }
}

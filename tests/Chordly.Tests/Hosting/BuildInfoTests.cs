using Chordly.Hosting;

namespace Chordly.Tests.Hosting;

public class BuildInfoTests
{
    [Theory]
    [InlineData("0.1.0+9fe669d268da4e2b5f69ec6b9ad0c7134c0ad935", "0.1.0")]
    [InlineData("1.2.3-beta.4+abc", "1.2.3-beta.4")]
    [InlineData("0.1.0", "0.1.0")]
    public void The_version_is_the_text_before_the_commit(string informational, string expected)
        => Assert.Equal(expected, BuildInfo.VersionOf(informational));

    [Fact]
    public void The_build_knows_its_version_and_commit()
    {
        Assert.StartsWith("0.1.2", BuildInfo.Version, StringComparison.Ordinal);
        Assert.DoesNotContain('+', BuildInfo.Version);
        Assert.NotEmpty(BuildInfo.Commit);
        Assert.Equal($"Chordly {BuildInfo.Version} (commit {BuildInfo.Commit})", BuildInfo.Text);
    }

    [Theory]
    [InlineData(true, "--version")]
    [InlineData(true, "--transport", "http", "--version")]
    [InlineData(false, "--transport", "http")]
    [InlineData(false)]
    public void Only_the_version_flag_asks_for_the_version(bool requested, params string[] args)
        => Assert.Equal(requested, BuildInfo.IsRequested(args));
}

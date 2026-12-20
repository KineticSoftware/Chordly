using Chordly.Tests.Support;

namespace Chordly.Tests.Repository;

/// <summary>Dependency updates arrive as reviewable pull requests (R-112).</summary>
public class DependabotConfigTests
{
    private static readonly string Config = File.ReadAllText(RepoRoot.File(".github", "dependabot.yml"));

    [Theory]
    [InlineData("nuget")]
    [InlineData("github-actions")]
    public void Every_kind_of_dependency_the_repository_has_is_covered(string ecosystem)
        => Assert.Contains($"package-ecosystem: {ecosystem}", Config, StringComparison.Ordinal);

    [Fact]
    public void The_packages_that_must_move_together_are_grouped()
    {
        Assert.Contains("\"NetCord*\"", Config, StringComparison.Ordinal);
        Assert.Contains("\"ModelContextProtocol*\"", Config, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ecosystems_match_what_the_repository_contains()
    {
        Assert.True(File.Exists(RepoRoot.File("Directory.Packages.props")));
        Assert.True(Directory.Exists(RepoRoot.File(".github", "workflows")));
        Assert.True(File.Exists(RepoRoot.File("global.json")));
        Assert.Contains("package-ecosystem: dotnet-sdk", Config, StringComparison.Ordinal);
    }
}

using System.Text.RegularExpressions;
using Chordly.Tests.Support;

namespace Chordly.Tests.Repository;

/// <summary>The workflows run with as little trust as they need (R-089).</summary>
public partial class WorkflowHardeningTests
{
    private static readonly string[] Workflows = Directory.GetFiles(RepoRoot.File(".github", "workflows"), "*.yml");

    [GeneratedRegex(@"^\s*(?:-\s*)?uses:\s*(\S+)", RegexOptions.Multiline)]
    private static partial Regex UsesLine();

    [GeneratedRegex(@"^permissions:\s*\r?\n\s+contents:\s*read\s*$", RegexOptions.Multiline)]
    private static partial Regex ReadOnlyByDefault();

    [Fact]
    public void There_are_workflows_to_check()
        => Assert.NotEmpty(Workflows);

    [Fact]
    public void Every_action_is_pinned_to_a_full_commit()
    {
        foreach (var workflow in Workflows)
        {
            foreach (Match use in UsesLine().Matches(File.ReadAllText(workflow)))
            {
                var reference = use.Groups[1].Value;

                // A workflow of this repository is called by path, and is the one of the commit that is running.
                if (reference.StartsWith("./", StringComparison.Ordinal))
                {
                    Assert.True(File.Exists(RepoRoot.File(reference[2..].Split('/'))), $"{Path.GetFileName(workflow)}: {reference} is not there.");
                    continue;
                }

                Assert.True(
                    Regex.IsMatch(reference, @"@[0-9a-f]{40}$"),
                    $"{Path.GetFileName(workflow)}: {reference} is not pinned to a commit SHA.");
            }
        }
    }

    [Fact]
    public void Every_workflow_is_read_only_unless_a_job_asks_for_more()
    {
        foreach (var workflow in Workflows)
        {
            Assert.True(ReadOnlyByDefault().IsMatch(File.ReadAllText(workflow)), $"{Path.GetFileName(workflow)} has no top-level permissions of contents: read.");
        }
    }

    [Fact]
    public void Only_the_release_workflow_can_publish_and_only_from_a_tag()
    {
        var release = File.ReadAllText(RepoRoot.File(".github", "workflows", "release.yml"));

        Assert.Contains("tags: [\"v*\"]", release, StringComparison.Ordinal);
        Assert.Contains("id-token: write", release, StringComparison.Ordinal);
        foreach (var workflow in Workflows.Where(w => Path.GetFileName(w) != "release.yml"))
        {
            var text = File.ReadAllText(workflow);
            Assert.DoesNotContain("id-token: write", text, StringComparison.Ordinal);
            Assert.DoesNotContain("nuget push", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Only_the_release_workflow_pushes_the_image_and_only_its_image_job_may_write_packages()
    {
        var release = File.ReadAllText(RepoRoot.File(".github", "workflows", "release.yml"));

        Assert.Contains("-p:ContainerRegistry=ghcr.io", release, StringComparison.Ordinal);
        Assert.Equal(1, release.Split("packages: write", StringSplitOptions.None).Length - 1);
        foreach (var workflow in Workflows.Where(w => Path.GetFileName(w) != "release.yml"))
        {
            var text = File.ReadAllText(workflow);
            Assert.DoesNotContain("packages: write", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ContainerRegistry", text, StringComparison.Ordinal);
        }
    }
}

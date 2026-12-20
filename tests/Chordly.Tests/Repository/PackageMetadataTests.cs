using System.Text.Json;
using System.Xml.Linq;
using Chordly.Tests.Support;

namespace Chordly.Tests.Repository;

/// <summary>
/// The NuGet package (for <c>dnx</c>) is described twice: in the csproj and in <c>.mcp/server.json</c>, which the MCP registry reads.
/// These tests keep the two in step, so a version bump in one place cannot leave the other behind.
/// </summary>
public class PackageMetadataTests
{
    private static readonly string[] ServerJsonPath = ["src", "Chordly", ".mcp", "server.json"];

    private static JsonElement ServerJson()
        => JsonElement.Parse(File.ReadAllText(RepoRoot.File(ServerJsonPath)));

    private static string Property(string name)
        => XDocument.Load(RepoRoot.File("src", "Chordly", "Chordly.csproj"))
            .Descendants(name).Select(e => e.Value.Trim()).FirstOrDefault()
            ?? throw new InvalidOperationException($"Chordly.csproj has no {name}.");

    [Fact]
    public void The_project_is_a_framework_dependent_mcp_server_tool()
    {
        Assert.Equal("true", Property("IsPackable"));
        Assert.Equal("true", Property("PackAsTool"));
        Assert.Equal("McpServer", Property("PackageType"));
        Assert.Equal("chordly", Property("ToolCommandName"));
        Assert.Equal("MIT", Property("PackageLicenseExpression"));
        Assert.DoesNotContain(XDocument.Load(RepoRoot.File("src", "Chordly", "Chordly.csproj")).Descendants("SelfContained"), _ => true);
    }

    [Fact]
    public void Server_json_names_this_package_and_version()
    {
        var json = ServerJson();
        var package = json.GetProperty("packages")[0];

        Assert.Equal("nuget", package.GetProperty("registryType").GetString());
        Assert.Equal(Property("PackageId"), package.GetProperty("identifier").GetString());
        Assert.Equal(Property("Version"), package.GetProperty("version").GetString());
        Assert.Equal(Property("Version"), json.GetProperty("version").GetString());
        Assert.Equal("stdio", package.GetProperty("transport").GetProperty("type").GetString());
        Assert.StartsWith("https://static.modelcontextprotocol.io/schemas/", json.GetProperty("$schema").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Server_json_description_fits_the_registry_limit()
    {
        // The registry rejects a description longer than 100 characters, and only says so when it is asked to validate.
        var description = ServerJson().GetProperty("description").GetString();
        Assert.False(string.IsNullOrWhiteSpace(description));
        Assert.True(description.Length <= 100, $"The description is {description.Length} characters; the registry allows 100.");
    }

    [Fact]
    public void The_package_names_its_owner_and_home_the_same_way_everywhere()
    {
        const string Home = "https://github.com/KineticSoftware/Chordly";
        var json = ServerJson();

        Assert.Equal("Kinetic Software", Property("Authors"));
        Assert.Equal("Kinetic Software", Property("Company"));
        Assert.Equal(Home, Property("PackageProjectUrl"));
        Assert.Equal(Home, Property("RepositoryUrl"));
        Assert.Equal(Home, json.GetProperty("repository").GetProperty("url").GetString());
        Assert.Equal("io.github.KineticSoftware/chordly", json.GetProperty("name").GetString());
        Assert.Contains("Kinetic Software", File.ReadAllText(RepoRoot.File("LICENSE")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_readme_names_the_registry_entry_so_the_mcp_registry_accepts_the_package()
    {
        var name = ServerJson().GetProperty("name").GetString();

        Assert.Contains($"mcp-name: {name}", File.ReadAllText(RepoRoot.File("README.md")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_bot_token_is_declared_as_a_required_secret_and_every_listed_variable_is_documented()
    {
        var variables = ServerJson().GetProperty("packages")[0].GetProperty("environmentVariables").EnumerateArray().ToList();
        var token = Assert.Single(variables, v => v.GetProperty("name").GetString() == "CHORDLY_DISCORD_TOKEN");
        Assert.True(token.GetProperty("isRequired").GetBoolean());
        Assert.True(token.GetProperty("isSecret").GetBoolean());

        var guide = File.ReadAllText(RepoRoot.File("docs", "CONFIGURATION.md"));
        Assert.All(variables, v => Assert.Contains(v.GetProperty("name").GetString()!, guide, StringComparison.Ordinal));
        Assert.All(variables, v => Assert.False(string.IsNullOrWhiteSpace(v.GetProperty("description").GetString())));
    }

    [Fact]
    public void The_package_ships_the_readme_and_server_json()
    {
        var project = File.ReadAllText(RepoRoot.File("src", "Chordly", "Chordly.csproj"));

        Assert.Contains("Include=\".mcp/server.json\" Pack=\"true\" PackagePath=\"/.mcp/\"", project, StringComparison.Ordinal);
        Assert.Contains("README.md\" Pack=\"true\"", project, StringComparison.Ordinal);
        Assert.Equal("README.md", Property("PackageReadmeFile"));
    }
}

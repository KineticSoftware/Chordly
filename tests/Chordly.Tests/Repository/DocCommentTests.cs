using System.Text.RegularExpressions;
using Chordly.Tests.Support;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;

namespace Chordly.Tests.Repository;

/// <summary>
/// Every method in the server (public or private, tool or helper, except generated logging methods) has an XML comment that matches its signature: a summary, one
/// <c>param</c> for each parameter, a <c>returns</c> unless it returns nothing, and a <c>typeparam</c> for each type parameter.
/// The compiler already fails the build when a comment names a parameter that does not exist or lists some parameters and not
/// others (CS1572, CS1573); this test adds the methods that have no comment at all or leave a parameter out. Whether the words
/// are still true is for review to judge.
/// </summary>
public partial class DocCommentTests
{
    [Fact]
    public void Every_method_has_an_xml_comment_that_matches_its_signature()
    {
        var problems = new List<string>();
        var source = RepoRoot.File("src", "Chordly");
        foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(RepoRoot.Path, file);
            if (relative.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || relative.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var cancel = TestContext.Current.CancellationToken;
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Parse), cancellationToken: cancel);
            foreach (var method in tree.GetRoot(cancel).DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                // A generated logging method is described by its message template.
                if (method.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() is "LoggerMessage" or "LoggerMessageAttribute"))
                {
                    continue;
                }

                var where = $"{relative}:{method.GetLocation().GetLineSpan().StartLinePosition.Line + 1} {method.Identifier.ValueText}";
                var comment = method.GetLeadingTrivia().Select(t => t.GetStructure()).OfType<DocumentationCommentTriviaSyntax>().LastOrDefault()?.ToFullString();
                if (comment is null)
                {
                    problems.Add($"{where}: no XML comment");
                    continue;
                }

                if (comment.Contains("<inheritdoc", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!Summary().IsMatch(comment))
                {
                    problems.Add($"{where}: empty or missing <summary>");
                }

                var documented = ParamTags().Matches(comment).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
                problems.AddRange(method.ParameterList.Parameters
                    .Where(p => !documented.Contains(p.Identifier.ValueText))
                    .Select(p => $"{where}: no <param name=\"{p.Identifier.ValueText}\">"));

                var typeParams = TypeParamTags().Matches(comment).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
                problems.AddRange((method.TypeParameterList?.Parameters ?? default)
                    .Where(p => !typeParams.Contains(p.Identifier.ValueText))
                    .Select(p => $"{where}: no <typeparam name=\"{p.Identifier.ValueText}\">"));

                if (!ReturnsNothing(method.ReturnType) && !comment.Contains("<returns>", StringComparison.Ordinal))
                {
                    problems.Add($"{where}: no <returns>");
                }
            }
        }

        Assert.True(problems.Count == 0, $"{problems.Count} method comment problem(s):\n{string.Join('\n', problems.Take(60))}");
    }

    private static bool ReturnsNothing(TypeSyntax type) => type.ToString() is "void" or "Task" or "ValueTask" or "System.Threading.Tasks.Task";

    [GeneratedRegex(@"<summary>\s*[^\s<]", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Summary();

    [GeneratedRegex(@"<param\s+name=""(\w+)""", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ParamTags();

    [GeneratedRegex(@"<typeparam\s+name=""(\w+)""", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TypeParamTags();
}

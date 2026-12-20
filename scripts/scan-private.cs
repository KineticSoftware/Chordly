// Looks for things that must never be published: bot and GitHub tokens, local paths, private e-mail addresses,
// and any value on a private list kept outside the repository (real server and people names, real IDs, old names).
//
//   dotnet scripts/scan-private.cs                      scan the tracked files of the working tree
//   dotnet scripts/scan-private.cs --rev <commit>       scan one commit
//   dotnet scripts/scan-private.cs --history            scan every commit reachable from HEAD
//   dotnet scripts/scan-private.cs --list <file>        the private list (default: the CHORDLY_SCAN_LIST variable)
//
// The list is a text file with one fixed string per line; blank lines and lines starting with # are ignored, and
// matching ignores case. Without a list only the built-in patterns run (and the script says so). The exit code is 1
// when anything is found. A finding names the rule, the file and the line, never the matched text, so a token that
// slipped in is not copied into a log. Run from the repository root.
using System.Diagnostics;

string? listPath = Environment.GetEnvironmentVariable("CHORDLY_SCAN_LIST");
string? rev = null;
var history = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--list" when i + 1 < args.Length: listPath = args[++i]; break;
        case "--rev" when i + 1 < args.Length: rev = args[++i]; break;
        case "--history": history = true; break;
        default:
            Console.Error.WriteLine("Usage: dotnet scripts/scan-private.cs [--list <file>] [--rev <commit> | --history]");
            return 2;
    }
}

// Built-in rules: extended regular expressions for git grep -E.
(string Name, string Pattern)[] patterns =
[
    ("Discord bot token", @"[MNO][A-Za-z0-9_-]{23,25}\.[A-Za-z0-9_-]{6}\.[A-Za-z0-9_-]{27,38}"),
    ("GitHub token", @"gh[pousr]_[A-Za-z0-9]{36,}"),
    ("GitHub fine-grained token", @"github_pat_[A-Za-z0-9_]{22,}"),
    ("private e-mail address", @"youngcraig@"),
    ("local Windows path", @"[A-Za-z]:\\(Users|code)\\"),
    ("local POSIX path", @"/(c|mnt/c)/(Users|code)/"),
];

var fixedTerms = new List<string>();
if (!string.IsNullOrEmpty(listPath) && File.Exists(listPath))
{
    foreach (var line in File.ReadAllLines(listPath))
    {
        var term = line.Trim();
        if (term.Length > 0 && term[0] != '#')
        {
            fixedTerms.Add(term);
        }
    }
}
else
{
    Console.WriteLine("No private list given (use --list or CHORDLY_SCAN_LIST): only the built-in patterns are checked.");
}

string[] revisions;
if (history)
{
    revisions = Git("rev-list", "HEAD").Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
else
{
    revisions = rev is null ? [""] : [rev];
}

var findings = 0;
foreach (var r in revisions)
{
    foreach (var (name, pattern) in patterns)
    {
        findings += Report(name, Grep(r, "-E", pattern), r);
    }

    for (var t = 0; t < fixedTerms.Count; t++)
    {
        findings += Report($"private list entry {t + 1}", Grep(r, "-F", fixedTerms[t], ignoreCase: true), r);
    }
}

var scope = history ? $"{revisions.Length} commits" : rev ?? "the working tree";
Console.WriteLine(findings == 0 ? $"Clean: nothing found in {scope}." : $"{findings} finding(s) in {scope}.");
return findings == 0 ? 0 : 1;

static (int ExitCode, string Output) Git(params string[] arguments)
{
    var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (var a in arguments)
    {
        info.ArgumentList.Add(a);
    }

    using var process = Process.Start(info)!;
    var output = process.StandardOutput.ReadToEnd();
    process.StandardError.ReadToEnd();
    process.WaitForExit();
    return (process.ExitCode, output);
}

// git grep exits 1 for no match and 128 for an error; the scanner itself and the generated route tables are skipped.
static IEnumerable<string> Grep(string rev, string mode, string pattern, bool ignoreCase = false)
{
    List<string> arguments = ["grep", "-nI", "--no-color", mode];
    if (ignoreCase)
    {
        arguments.Add("-i");
    }

    arguments.AddRange(["-e", pattern]);
    if (rev.Length > 0)
    {
        arguments.Add(rev);
    }

    arguments.AddRange(["--", ".", ":!scripts/scan-private.cs"]);
    var (code, output) = Git([.. arguments]);
    if (code > 1)
    {
        throw new InvalidOperationException($"git grep failed with exit code {code}.");
    }

    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}

static int Report(string rule, IEnumerable<string> hits, string rev)
{
    var count = 0;
    foreach (var hit in hits)
    {
        // "rev:path:line:text" or "path:line:text": keep everything before the matched text.
        var parts = hit.Split(':', rev.Length > 0 ? 4 : 3);
        var where = rev.Length > 0 ? $"{rev[..Math.Min(9, rev.Length)]}:{parts[1]}:{parts[2]}" : $"{parts[0]}:{parts[1]}";
        Console.WriteLine($"  {rule}: {where}");
        count++;
    }

    return count;
}

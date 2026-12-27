// Writes one system's unit test results, and its line coverage when given, as Markdown. The Test workflow puts it in the
// pull request's report comment.
//
// Usage: dotnet scripts/test-report.cs <system name> <results.trx> [<Summary.json from reportgenerator>]
// The coverage minimum comes from the MIN_LINE_COVERAGE environment variable.
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;

// Windows would otherwise write names outside its code page as question marks.
Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: dotnet scripts/test-report.cs <system name> <results.trx> [<Summary.json>]");
    return 2;
}

const int MostFailuresNamed = 20;
var (system, results) = (args[0], args[1]);
if (!File.Exists(results))
{
    // The run ended before it could write its results: a build failure or a crash.
    Console.WriteLine($"**Unit tests, {system}:** no results. See the run.");
    return 0;
}

var trx = XDocument.Load(results).Root!;
var ns = trx.Name.Namespace;
var counters = trx.Element(ns + "ResultSummary")!.Element(ns + "Counters")!;
int Count(string name) => int.Parse(counters.Attribute(name)!.Value, CultureInfo.InvariantCulture);

var times = trx.Element(ns + "Times")!;
var took = DateTimeOffset.Parse(times.Attribute("finish")!.Value, CultureInfo.InvariantCulture)
    - DateTimeOffset.Parse(times.Attribute("start")!.Value, CultureInfo.InvariantCulture);
var failed = trx.Descendants(ns + "UnitTestResult")
    .Where(r => r.Attribute("outcome")?.Value is not ("Passed" or "NotExecuted"))
    .Select(r => r.Attribute("testName")!.Value)
    .ToList();

Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"**Unit tests, {system}:** {Count("passed"):N0} passed, {Count("failed"):N0} failed, {Count("notExecuted"):N0} skipped of {Count("total"):N0} in {(int)took.TotalMinutes}m {took.Seconds:00}s."));

if (args.Length > 2 && File.Exists(args[2]))
{
    var coverage = JsonNode.Parse(File.ReadAllText(args[2]))!["summary"]!;
    var minimum = Environment.GetEnvironmentVariable("MIN_LINE_COVERAGE");
    var floor = string.IsNullOrEmpty(minimum) ? string.Empty : $", minimum {minimum}%";
    Console.WriteLine(FormattableString.Invariant(
        $"\nLine coverage {coverage["linecoverage"]}% ({coverage["coveredlines"]} of {coverage["coverablelines"]} lines){floor}."));
}

if (failed.Count > 0)
{
    // Each name is put on one line and starts with its class, so none can end the fence.
    Console.WriteLine("\nFailed:\n\n~~~~text");
    foreach (var name in failed.Take(MostFailuresNamed))
    {
        Console.WriteLine(name.ReplaceLineEndings(" "));
    }

    if (failed.Count > MostFailuresNamed)
    {
        Console.WriteLine($"and {failed.Count - MostFailuresNamed} more");
    }

    Console.WriteLine("~~~~");
}

return 0;

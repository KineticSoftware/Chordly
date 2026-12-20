// Fails when line coverage is below the minimum. Used by the Test workflow.
//
// Usage: dotnet scripts/check-coverage.cs <Summary.json from reportgenerator>
// The minimum comes from the MIN_LINE_COVERAGE environment variable; the result is also appended to GITHUB_STEP_SUMMARY when it is set.
using System.Globalization;
using System.Text.Json.Nodes;

if (args.Length < 1)
{
    Console.Error.WriteLine("Usage: dotnet scripts/check-coverage.cs <Summary.json>");
    return 2;
}

var summary = JsonNode.Parse(File.ReadAllText(args[0]))!["summary"]!;
var lines = double.Parse(summary["linecoverage"]!.ToString(), CultureInfo.InvariantCulture);
var minimum = double.Parse(Environment.GetEnvironmentVariable("MIN_LINE_COVERAGE") ?? throw new InvalidOperationException("MIN_LINE_COVERAGE is not set."), CultureInfo.InvariantCulture);
var text = FormattableString.Invariant($"Line coverage {lines}% ({summary["coveredlines"]} of {summary["coverablelines"]} lines), minimum {minimum}%.");

if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } stepSummary)
{
    File.AppendAllText(stepSummary, $"\n{text}\n");
}

Console.WriteLine(text);
if (lines < minimum)
{
    Console.WriteLine($"::error::Line coverage {lines}% is below the minimum of {minimum}%.");
    return 1;
}

return 0;

using System.Globalization;
using System.Text;

namespace Chordly.Tests.Live;

/// <summary>
/// Where the time of a live run goes: by section, by line of the report, and by what it was spent on. The steps it counts run one
/// after the other, so the time of a line is all that passed since the line before it, with every quiet call and wait in between. Parts
/// that run at the same time each have times of their own, which are joined at the end.
/// </summary>
internal sealed class LiveTimes
{
    private const int Slowest = 25;

    private readonly TimeProvider _time;
    private readonly Mark _start;
    private readonly List<Entry> _sections = [];
    private readonly List<Entry> _steps = [];
    private Mark _section;
    private Mark _step;
    private string? _sectionName;
    private Spent _spent;
    private bool _joined;

    /// <summary>Starts counting.</summary>
    /// <param name="time">The clock.</param>
    public LiveTimes(TimeProvider time)
    {
        _time = time;
        _start = _section = _step = Now();
    }

    /// <summary>Starts a section, which ends the one before it.</summary>
    /// <param name="name">What the report calls it.</param>
    public void Section(string name)
    {
        EndSection();
        _sectionName = name;
        _section = _step = Now();
    }

    /// <summary>Counts a pause that was made before a call.</summary>
    /// <param name="took">How long it was.</param>
    public void Paused(TimeSpan took) => _spent = _spent with { Paused = _spent.Paused + took };

    /// <summary>Counts a call of a tool.</summary>
    /// <param name="took">How long the answer took.</param>
    public void Called(TimeSpan took) => _spent = _spent with { Called = _spent.Called + took, Calls = _spent.Calls + 1 };

    /// <summary>Keeps the time since the line before for a line of the report.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    public void Step(string tool, string step)
    {
        var now = Now();
        _steps.Add(Since($"{tool}: {step}", _step, now));
        _step = now;
    }

    /// <summary>Times for a part that runs at the same time as others. It ends the section, and counts nothing here until it is joined.</summary>
    /// <returns>The times, which start now.</returns>
    public LiveTimes Beside()
    {
        EndSection();
        return new LiveTimes(_time);
    }

    /// <summary>Takes in the times of parts that ran at the same time and are over. What comes after them needs a section of its own.</summary>
    /// <param name="parts">The times of the parts.</param>
    public void Join(IEnumerable<LiveTimes> parts)
    {
        foreach (var part in parts)
        {
            part.EndSection();
            _sections.AddRange(part._sections);
            _steps.AddRange(part._steps);
            _spent = new(_spent.Paused + part._spent.Paused, _spent.Called + part._spent.Called, _spent.Calls + part._spent.Calls);
        }

        _joined = true;
        _section = _step = Now();
    }

    /// <summary>The times as Markdown: the whole run, its sections in order, and its slowest lines. It ends the last section.</summary>
    /// <returns>The text.</returns>
    public string Report()
    {
        EndSection();
        var report = new StringBuilder("### Where the time went\n\n");
        var whole = Since("**The whole run**", _start, Now());
        Table(report, "Section", _joined ? _sections : [.. _sections, whole]);
        if (_joined)
        {
            // Time that was spent in several parts at once does not add up to the time that passed, so what it was spent on is left out.
            report.Append(CultureInfo.InvariantCulture, $"| All sections, one after the other | {_sections.Sum(section => section.Took.TotalSeconds):F1} | | | | |\n");
            report.Append(CultureInfo.InvariantCulture, $"| {whole.Name} | {whole.Took.TotalSeconds:F1} | {whole.Spent.Calls} | | | |\n");
        }

        report.Append("\n### The slowest steps\n\n");
        Table(report, "Step", _steps.OrderByDescending(step => step.Took).Take(Slowest));
        return report.ToString();
    }

    private static void Table(StringBuilder report, string what, IEnumerable<Entry> entries)
    {
        report.Append("| ").Append(what).Append(" | Seconds | Calls | In calls | In pauses | Other waits |\n|---|---:|---:|---:|---:|---:|\n");
        foreach (var (name, took, spent) in entries)
        {
            report.Append(CultureInfo.InvariantCulture, $"| {name} | {took.TotalSeconds:F1} | {spent.Calls} | {spent.Called.TotalSeconds:F1} | {spent.Paused.TotalSeconds:F1} | {(took - spent.Called - spent.Paused).TotalSeconds:F1} |\n");
        }
    }

    /// <summary>Ends the section, if there is one.</summary>
    public void EndSection()
    {
        if (_sectionName is { } name)
        {
            _sections.Add(Since(name, _section, Now()));
            _sectionName = null;
        }
    }

    private Mark Now() => new(_time.GetTimestamp(), _spent);

    private Entry Since(string name, Mark from, Mark to)
        => new(name, _time.GetElapsedTime(from.At, to.At), new Spent(to.Spent.Paused - from.Spent.Paused, to.Spent.Called - from.Spent.Called, to.Spent.Calls - from.Spent.Calls));

    private readonly record struct Spent(TimeSpan Paused, TimeSpan Called, int Calls);

    private readonly record struct Mark(long At, Spent Spent);

    private sealed record Entry(string Name, TimeSpan Took, Spent Spent);
}

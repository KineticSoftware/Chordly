using System.Globalization;
using System.Text;

namespace Chordly.Tests.Live;

/// <summary>What is known of a test bot once it was asked.</summary>
/// <param name="Bot">The bot.</param>
/// <param name="Left">What it has left, or null when it cannot be used.</param>
/// <param name="Problem">Why it cannot be used, or why what it has left is not known; null when there is no such problem.</param>
internal sealed record LiveBotAnswer(LiveTestBot Bot, LiveRoleLimits? Left, string? Problem)
{
    /// <summary>How good a choice it is: 0 has enough, 1 lacks edits of roles, 2 did not say, 3 can make too few roles, and null cannot be used.</summary>
    public int? Rank => Left is not { } left ? null
        : Problem is not null ? 2
        : left.NoRun is not null ? 3
        : left.NoEdits is not null ? 1 : 0;

    /// <summary>Why it was not good enough, or null when it was.</summary>
    public string? Why => Problem ?? Left?.NoRun ?? Left?.NoEdits;
}

/// <summary>The test bot a run uses, and what became of the others that were asked.</summary>
/// <param name="Answer">What is known of the chosen bot.</param>
/// <param name="PassedOver">The other bots that were asked.</param>
/// <param name="Count">How many bots there are.</param>
internal sealed record LiveBotChoice(LiveBotAnswer Answer, IReadOnlyList<LiveBotAnswer> PassedOver, int Count)
{
    /// <summary>The chosen bot.</summary>
    public LiveTestBot Bot => Answer.Bot;

    /// <summary>Why the run cannot go on, or null when it can. It names every bot that was asked.</summary>
    public string? NoRun => Answer.Rank != 3 ? null : $"No test bot has enough left. {Lines(' ', PassedOver.Append(Answer).OrderBy(answer => answer.Bot.Number))}";

    /// <summary>Which bot was chosen, and why the others that were asked were not, or that none has enough, for the log.</summary>
    /// <returns>The lines, which name the bots by number alone.</returns>
    public string Report()
    {
        if (NoRun is { } none)
        {
            return none;
        }

        var chosen = string.Create(CultureInfo.InvariantCulture, $"This run used {Bot}, of {Count} that are set.");
        return PassedOver.Count == 0 ? chosen : $"{chosen}\n{Lines('\n', PassedOver)}";
    }

    /// <summary>Why some bots were not good enough.</summary>
    /// <param name="between">What stands between two of them.</param>
    /// <param name="answers">What is known of the bots.</param>
    /// <returns>The text.</returns>
    private static string Lines(char between, IEnumerable<LiveBotAnswer> answers)
        => new StringBuilder().AppendJoin(between, answers.Select(answer => $"Not {answer.Bot}: {answer.Why}")).ToString();
}

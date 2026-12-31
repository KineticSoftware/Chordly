using System.Text.RegularExpressions;

namespace Chordly.Tests.Live;

/// <summary>What an answer that is kept out of the report must and must not hold, each with the name the report uses for it.</summary>
/// <param name="Holds">What the answer must hold.</param>
/// <param name="Lacks">What it must not hold.</param>
internal sealed record HiddenTexts((string Name, string Text)[] Holds, params (string Name, string Text)[] Lacks);

/// <content>Reading answers that the public report must not show.</content>
internal sealed partial class LiveRun
{
    /// <summary>
    /// As <see cref="ExpectAsync"/>, for an answer that can hold an invite that still works or a member's name or ID. The report
    /// only names what is wrong. It asks again for a while, as Discord finishes some changes to an invite in the background.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="texts">What the answer must and must not hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task ExpectHiddenAsync(string tool, string step, HiddenTexts texts, params (string Name, object? Value)[] arguments)
    {
        arguments = await WithServerAsync(tool, arguments);
        LivePatience patience = new(7, _beforeAnotherTry);
        while (true)
        {
            var (isError, text) = await RawAsync(_live, tool, arguments);
            var (outcome, note) = JudgeHidden(isError, text, texts);
            if (outcome == Outcome.Passed || !await patience.WaitAsync())
            {
                Record(tool, step, outcome, note);
                return;
            }
        }
    }

    /// <summary>What an answer means that must not be shown, and what the report says of it.</summary>
    /// <param name="isError">Whether the call ended in an error.</param>
    /// <param name="text">The text of the answer.</param>
    /// <param name="texts">What the answer must and must not hold.</param>
    /// <returns>The outcome and the note, which holds nothing of the answer but Discord's own error.</returns>
    internal static (Outcome Outcome, string Note) JudgeHidden(bool isError, string text, HiddenTexts texts)
    {
        if (isError)
        {
            var said = DiscordSaid().Match(text) is { Success: true } error ? error.Value : "an error that is not shown here";
            return (PermissionError().IsMatch(text) ? Outcome.NoPermission : Outcome.Failed, "The call failed: " + said);
        }

        if (RefusedPart(text) is { } part)
        {
            return (Judge(part), "Discord did not give a part of the answer: " + (DiscordSaid().Match(part) is { Success: true } refusal ? refusal.Value : "it is not shown here why"));
        }

        foreach (var (name, wanted) in texts.Holds)
        {
            if (!text.Contains(wanted, StringComparison.Ordinal))
            {
                return (Outcome.Failed, $"The answer, which is not shown here, does not hold {name}.");
            }
        }

        foreach (var (name, unwanted) in texts.Lacks)
        {
            if (text.Contains(unwanted, StringComparison.Ordinal))
            {
                return (Outcome.Failed, $"The answer, which is not shown here, still holds {name}.");
            }
        }

        return (Outcome.Passed, string.Empty);
    }

    [GeneratedRegex(@"Discord API error \d+: [^(\n]*\(Discord error \d+\)")]
    private static partial Regex DiscordSaid();
}

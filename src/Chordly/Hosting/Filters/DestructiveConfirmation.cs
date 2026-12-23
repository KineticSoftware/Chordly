using Chordly.Configuration;
using Chordly.Hosting.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ModelContextProtocol;

namespace Chordly.Hosting.Filters;

/// <summary>
/// Optional confirmation before a destructive tool runs (R-019). Off by default: the normal protection is the client's own approval
/// prompt, driven by the tools' annotations. With <see cref="ChordlyOptions.ConfirmDestructive"/> on, the server also asks the
/// person through MCP elicitation, naming the tool and its arguments; nothing is changed unless they accept. A client that does not
/// support elicitation (and a stateless HTTP session, which has no way to ask) is not asked, and the call runs as usual.
/// </summary>
internal static class DestructiveConfirmation
{
    /// <summary>
    /// Adds the confirmation filter. Add it before the time limit so the time a person takes to answer does not count against the call.
    /// </summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder WithDiscordConfirmation(this IMcpServerBuilder builder)
        => builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
        {
            // Preview mode changes nothing, so there is nothing to confirm.
            var enabled = context.Services?.GetService<IOptions<ChordlyOptions>>()?.Value is { ConfirmDestructive: true, Preview: false };
            var annotations = (context.MatchedPrimitive as McpServerTool)?.ProtocolTool.Annotations;
            if (!enabled || annotations?.DestructiveHint != true || context.Server.ClientCapabilities?.Elicitation is null)
            {
                return await next(context, cancellationToken);
            }

            var tool = context.Params?.Name ?? "(unknown)";
            ElicitResult answer;
            try
            {
                answer = await context.Server.ElicitAsync(new ElicitRequestParams { Message = Question(tool, context.Params?.Arguments), RequestedSchema = new() }, cancellationToken);
            }
            catch (InvalidOperationException)
            {
                // The client turned out not to take elicitation (a stateless session, say): carry on as if it were off.
                return await next(context, cancellationToken);
            }
            catch (McpException ex)
            {
                return Stopped($"Could not ask for confirmation of {tool} ({ex.Message}), so it was not run. Nothing was changed.");
            }

            return answer.IsAccepted
                ? await next(context, cancellationToken)
                : Stopped($"The person did not confirm {tool} ({(string.IsNullOrEmpty(answer.Action) ? "no answer" : answer.Action)}), so it was not run. Nothing was changed.");
        }));

    /// <summary>The question the person sees: what would run, with which arguments.</summary>
    /// <param name="tool">The tool's name.</param>
    /// <param name="arguments">The arguments the client sent, or null.</param>
    /// <returns>The text of the question.</returns>
    internal static string Question(string tool, IDictionary<string, System.Text.Json.JsonElement>? arguments)
    {
        var shown = ToolCallLog.FormatArguments(arguments);
        return $"Run {tool}{(shown.Length == 0 ? string.Empty : " with " + shown)}? This can destroy data in the Discord server. Accept to run it, or decline to cancel.";
    }

    /// <summary>The error result for a call that was not confirmed.</summary>
    /// <param name="text">What the model reads.</param>
    /// <returns>The result, marked as an error.</returns>
    private static CallToolResult Stopped(string text) => new() { IsError = true, Content = [new TextContentBlock { Text = text }] };
}

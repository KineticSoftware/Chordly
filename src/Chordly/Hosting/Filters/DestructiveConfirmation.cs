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
/// person through MCP elicitation, naming the tool and its arguments; nothing is changed unless they accept. When the person cannot
/// be asked, because the client does not support elicitation or speaks a protocol version that has no way to ask over stateless
/// HTTP, the call is refused: an operator who asked for confirmation gets no unconfirmed destructive calls. A call with a
/// missing or wrongly typed argument is refused before anything is asked (see <see cref="ArgumentBinding"/>).
/// </summary>
internal static class DestructiveConfirmation
{
    /// <summary>The name the question goes by when the client answers it by sending the call again.</summary>
    private const string QuestionKey = "confirm";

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
            if (!enabled || annotations?.DestructiveHint != true)
            {
                return await next(context, cancellationToken);
            }

            var tool = context.Params?.Name ?? "(unknown)";
            if (!TakesAQuestion(context.Server.ClientCapabilities?.Elicitation))
            {
                return Stopped(CannotAsk(tool));
            }

            // A call whose arguments cannot be read would be refused after the person had agreed to it, so refuse it now.
            if (ArgumentBinding.Explain((McpServerTool)context.MatchedPrimitive!, context.Params?.Arguments) is { } problem)
            {
                throw new McpException(problem);
            }

            var question = new ElicitRequestParams { Message = Question(tool, context.Params?.Arguments), RequestedSchema = new() };
            ElicitResult? answer;
            if (context.Server.IsMrtrSupported)
            {
                // The question goes back as the result of this call, and the client sends the call again with the answer. It is
                // the only way to ask over stateless HTTP, where the server cannot send the client a request of its own.
                if (context.Params?.InputResponses is not { } responses || !responses.TryGetValue(QuestionKey, out var response))
                {
                    throw new InputRequiredException(new Dictionary<string, InputRequest> { [QuestionKey] = InputRequest.ForElicitation(question) }, requestState: null);
                }

                answer = Read(response);
            }
            else
            {
                try
                {
                    answer = await context.Server.ElicitAsync(question, cancellationToken);
                }
                catch (InvalidOperationException)
                {
                    return Stopped(CannotAsk(tool));
                }
                catch (McpException ex)
                {
                    return Stopped($"Could not ask for confirmation of {tool} ({ex.Message}), so it was not run. Nothing was changed.");
                }
            }

            return answer?.IsAccepted == true
                ? await next(context, cancellationToken)
                : Stopped($"The person did not confirm {tool} ({(string.IsNullOrEmpty(answer?.Action) ? "no answer" : answer.Action)}), so it was not run. Nothing was changed.");
        }));

    /// <summary>Whether a client says it can show a question in a form. A client that names only links cannot.</summary>
    /// <param name="elicitation">What the client declared.</param>
    /// <returns>True when a question can be put to the person.</returns>
    private static bool TakesAQuestion(ElicitationCapability? elicitation)
        => elicitation is not null && (elicitation.Form is not null || elicitation.Url is null);

    /// <summary>The answer a client sent back with the call.</summary>
    /// <param name="response">What the client sent for the question.</param>
    /// <returns>The answer, or null when it cannot be read.</returns>
    private static ElicitResult? Read(InputResponse response)
    {
        try
        {
            return response.Deserialize(InputResponse.ElicitResultJsonTypeInfo);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Why a call was refused when nobody could be asked.</summary>
    /// <param name="tool">The tool's name.</param>
    /// <returns>The text the model reads.</returns>
    private static string CannotAsk(string tool)
        => $"CHORDLY_CONFIRM_DESTRUCTIVE is on and this client cannot be asked to confirm {tool}, so it was not run. Nothing was changed. " +
           "Use a client that supports MCP elicitation (over HTTP it must also use protocol 2026-07-28 or later), or have the operator turn the setting off and restart the server.";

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

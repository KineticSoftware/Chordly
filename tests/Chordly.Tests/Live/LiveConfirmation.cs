using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Chordly.Tests.Live;

/// <summary>Stands in for the person who is asked before a destructive tool runs. It says no until told to say yes.</summary>
internal sealed class LiveConfirmation
{
    public LiveConfirmation()
        => Options = new McpClientOptions
        {
            Capabilities = new ClientCapabilities { Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() } },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (question, _) =>
                {
                    Asked.Add(question?.Message ?? string.Empty);
                    return ValueTask.FromResult(new ElicitResult { Action = Accepts ? "accept" : "decline" });
                },
            },
        };

    /// <summary>Whether the answer is yes.</summary>
    public bool Accepts { get; set; }

    /// <summary>The questions that were put.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>What the client is started with.</summary>
    public McpClientOptions Options { get; }
}

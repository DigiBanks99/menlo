using Microsoft.Extensions.AI;
using System.Text.Json;

namespace Menlo.AI.Proposals;

/// <summary>
/// The pre-use hook of the proposal agent's run: the proposal tools are refused until the analysis has been read. A
/// refusal is an answer the agent reads and corrects itself from, not an error. It also knows whether the analysis was
/// read, which the pass needs.
/// </summary>
internal sealed class AnalysisRead
{
    /// <summary>
    /// Gets whether the analysis was read in this run.
    /// </summary>
    public bool WasRead { get; private set; }

    /// <summary>
    /// Wraps the read-the-analysis tool so its use is noted, which lets the proposal tools through.
    /// </summary>
    public AIFunction Record(AIFunction function) => new Hooked(function, () => null, () => WasRead = true);

    /// <summary>
    /// Wraps a proposal tool so it is refused until the analysis has been read.
    /// </summary>
    public AIFunction Guard(AIFunction function) => new Hooked(
        function,
        () => WasRead ? null : $"Read the analysis first: call {ReadAnalysisTool.Name}, then use the tools again.",
        () => { });

    private sealed class Hooked(AIFunction inner, Func<string?> refuse, Action used) : DelegatingAIFunction(inner)
    {
        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            if (refuse() is { } message)
            {
                return JsonSerializer.Serialize(new { status = "refused", reason = "analysisNotRead", message });
            }

            object? result = await base.InvokeCoreAsync(arguments, cancellationToken);
            used();
            return result;
        }
    }
}

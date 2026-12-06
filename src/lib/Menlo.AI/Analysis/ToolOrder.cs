using Microsoft.Extensions.AI;
using System.Text.Json;

namespace Menlo.AI.Analysis;

/// <summary>
/// The order the analysis agent's tools must be used in, for one run: the whole-year tool is refused until the line tool
/// and the previous-years tool have each been called at least once. A refusal is an answer the agent reads and corrects
/// itself from, not an error. It also knows whether the whole year was read, which the analysis needs.
/// </summary>
internal sealed class ToolOrder
{
    internal const string LineRead = "line_over_period";
    internal const string HistoryRead = "previous_years";

    private readonly HashSet<string> _called = [];

    /// <summary>
    /// Gets whether the whole-year tool answered in this run.
    /// </summary>
    public bool WholeYearRead { get; private set; }

    /// <summary>
    /// Wraps a tool so its use is noted, which lets the whole-year tool through.
    /// </summary>
    public AIFunction Record(AIFunction function, string name) => new Hooked(function, () => null, () => _called.Add(name));

    /// <summary>
    /// Wraps the whole-year tool so it is refused until the line and previous-years tools have each been called.
    /// </summary>
    public AIFunction GuardWholeYear(AIFunction function) => new Hooked(
        function,
        () => _called.Contains(LineRead) && _called.Contains(HistoryRead)
            ? null
            : "Read lines first: use line_over_period and previous_years at least once each, then call whole_year again.",
        () => WholeYearRead = true);

    private sealed class Hooked(AIFunction inner, Func<string?> refuse, Action used) : DelegatingAIFunction(inner)
    {
        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            if (refuse() is { } message)
            {
                return JsonSerializer.Serialize(new { status = "refused", message });
            }

            object? result = await base.InvokeCoreAsync(arguments, cancellationToken);
            used();
            return result;
        }
    }
}

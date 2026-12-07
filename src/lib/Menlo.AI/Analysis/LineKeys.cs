using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.AI.Analysis;

/// <summary>
/// The short keys (L1, L2, ...) the agents name a budget's lines by, so a model can't name a line that isn't there.
/// Income comes first, then expenses, each by name.
/// </summary>
internal static class LineKeys
{
    /// <summary>
    /// Puts a budget's lines in the order their keys follow: L1 is the first.
    /// </summary>
    public static List<Line> Order(Menlo.Lib.Budget.Entities.Budget budget) =>
        [.. budget.Lines.OrderBy(l => l.Direction).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Gets each ordered line's key.
    /// </summary>
    public static Dictionary<string, LineId> ByKey(IReadOnlyList<Line> lines) =>
        lines.Select((line, index) => (line, index)).ToDictionary(x => $"L{x.index + 1}", x => x.line.Id);
}

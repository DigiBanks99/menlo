using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What the budget remembers of a suggestion a member dropped: the line, what the agent noticed and how the line was
/// doing then. The agent doesn't make the same suggestion again until the line is doing worse. It belongs to one year's
/// budget, so a new year starts without it. It is only changed through the budget.
/// </summary>
public sealed class DroppedSuggestion
{
    private DroppedSuggestion(BudgetId budgetId, LineId lineId, SuggestionTrigger trigger, VarianceBand band)
    {
        BudgetId = budgetId;
        LineId = lineId;
        Trigger = trigger;
        Band = band;
    }

    /// <summary>Gets the ID of the budget the suggestion was dropped from.</summary>
    public BudgetId BudgetId { get; }

    /// <summary>Gets the line the suggestion was about.</summary>
    public LineId LineId { get; }

    /// <summary>Gets what the agent noticed.</summary>
    public SuggestionTrigger Trigger { get; }

    /// <summary>Gets how the line was doing when the suggestion was dropped.</summary>
    public VarianceBand Band { get; private set; }

    /// <summary>
    /// Whether the agent may suggest this again: only when the line is doing worse than when it was dropped.
    /// </summary>
    /// <param name="band">How the line is doing now.</param>
    public bool AllowsSuggestingAt(VarianceBand band) =>
        // Keeps the order the bands were declared in, which counts Better as above OnPlan; #935 changes this to severity
        DeclaredOrder.IndexOf(band) > DeclaredOrder.IndexOf(Band);

    private static readonly List<VarianceBand> DeclaredOrder = [.. VarianceBand.All];

    internal static DroppedSuggestion Remember(BudgetId budgetId, LineId lineId, SuggestionTrigger trigger, VarianceBand band) =>
        new(budgetId, lineId, trigger, band);

    internal void Update(VarianceBand band) => Band = band;
}

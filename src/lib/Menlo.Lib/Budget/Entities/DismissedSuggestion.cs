using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What the budget remembers of a suggestion a member dismissed: the line, what the agent noticed and how the line was
/// doing then. A suggestion a net triggered also remembers that net and its lowest planned figure. The agent doesn't make
/// the same suggestion again until the line is doing worse or, for a net, the net's lowest planned figure is lower. It belongs to one year's
/// budget, so a new year starts without it. It is only changed through the budget.
/// </summary>
public sealed class DismissedSuggestion
{
    private DismissedSuggestion(BudgetId budgetId, LineId lineId, SuggestionTrigger trigger, VarianceBand band)
    {
        BudgetId = budgetId;
        LineId = lineId;
        Trigger = trigger;
        Band = band;
    }

    /// <summary>Gets the ID of the budget the suggestion was dismissed from.</summary>
    public BudgetId BudgetId { get; }

    /// <summary>Gets the line the suggestion was about.</summary>
    public LineId LineId { get; }

    /// <summary>Gets what the agent noticed.</summary>
    public SuggestionTrigger Trigger { get; }

    /// <summary>Gets how the line was doing when the suggestion was dismissed.</summary>
    public VarianceBand Band { get; private set; }

    /// <summary>Gets the member whose net triggered the suggestion, or <see langword="null"/> for the household's or for no net.</summary>
    public UserId? NetMemberId { get; private set; }

    /// <summary>Gets the net's lowest planned figure when the suggestion was dismissed, or <see langword="null"/> when no net triggered it.</summary>
    public Money? NetLowestPlanned { get; private set; }

    /// <summary>Gets the net that triggered the suggestion with its lowest planned figure, or <see langword="null"/> when none did.</summary>
    public NetFigure? Net => NetLowestPlanned is { } lowest ? new NetFigure(NetMemberId, lowest) : null;

    /// <summary>
    /// Whether the agent may suggest this again: when the line is more severe than when it was dismissed or, for a
    /// suggestion a net triggered, when that net's lowest planned figure is now lower. A memory with no net goes by the
    /// band alone.
    /// </summary>
    /// <param name="band">How the line is doing now.</param>
    /// <param name="net">The net now, with its lowest planned figure, when a net triggers the suggestion.</param>
    public bool AllowsSuggestingAt(VarianceBand band, NetFigure? net = null) =>
        band.IsWorseThan(Band) || (net is { } now && Net is { } remembered && now.IsLowerThan(remembered));

    internal static DismissedSuggestion Remember(BudgetId budgetId, LineId lineId, SuggestionTrigger trigger, VarianceBand band, NetFigure? net) =>
        new(budgetId, lineId, trigger, band) { NetMemberId = net?.MemberId, NetLowestPlanned = net?.LowestPlanned };

    internal void Update(VarianceBand band, NetFigure? net)
    {
        Band = band;
        NetMemberId = net?.MemberId;
        NetLowestPlanned = net?.LowestPlanned;
    }
}

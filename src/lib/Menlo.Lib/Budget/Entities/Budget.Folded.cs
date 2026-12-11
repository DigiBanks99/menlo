using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What next year's budget remembers of the triggers folded into it at year copy.
/// </summary>
public sealed partial class Budget
{
    private readonly List<FoldedTrigger> _foldedTriggers = [];
    private readonly List<FoldedProposalChange> _foldedProposalChanges = [];

    /// <summary>
    /// Gets the triggers that had happened when this budget was copied from the year before and were folded into it:
    /// each with its name and month. A budget made any other way has none.
    /// </summary>
    public IReadOnlyCollection<FoldedTrigger> FoldedTriggers => _foldedTriggers.AsReadOnly();

    /// <summary>
    /// Gets the conditional changes year copy dismissed from proposals because their trigger had happened and was folded
    /// in. A budget made any other way has none.
    /// </summary>
    public IReadOnlyCollection<FoldedProposalChange> FoldedProposalChanges => _foldedProposalChanges.AsReadOnly();
}

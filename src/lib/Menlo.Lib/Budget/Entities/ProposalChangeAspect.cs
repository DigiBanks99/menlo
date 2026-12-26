namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What about its line a staged change changes. Two proposals clash only when they change the same aspect of the same
/// line in a shared month.
/// </summary>
public enum ProposalChangeAspect
{
    /// <summary>What the line plans.</summary>
    Amounts,

    /// <summary>Who pays for the line.</summary>
    Payers,

    /// <summary>How much of the line its rental units carry.</summary>
    RentalShares
}

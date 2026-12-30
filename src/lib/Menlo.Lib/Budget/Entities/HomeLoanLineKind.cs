namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a line of the home loan is for.
/// </summary>
public enum HomeLoanLineKind
{
    /// <summary>The interest, which the loan works out.</summary>
    Interest = 0,

    /// <summary>The part of the repayment that lowers what is owed, which the loan works out.</summary>
    Capital = 1,

    /// <summary>What the household pays on top of the repayment.</summary>
    ExtraPayments = 2,

    /// <summary>The insurance of the building.</summary>
    HomeownersInsurance = 3,

    /// <summary>The insurance that pays off the loan.</summary>
    BondInsurance = 4,

    /// <summary>The fee the bank charges every month.</summary>
    MonthlyFee = 5
}

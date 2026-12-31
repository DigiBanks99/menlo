using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Money the household drew from its home loan. It raises what is owed, and isn't income.
/// </summary>
public sealed class HomeLoanWithdrawal
{
    /// <summary>
    /// Makes a withdrawal, for the budget and for EF Core hydration.
    /// </summary>
    /// <param name="id">Its ID.</param>
    /// <param name="date">The day it was drawn.</param>
    /// <param name="amount">The amount.</param>
    public HomeLoanWithdrawal(HomeLoanWithdrawalId id, DateOnly date, Money amount)
    {
        Id = id;
        Date = date;
        Amount = amount;
    }

    /// <summary>Gets the unique identifier for this withdrawal.</summary>
    public HomeLoanWithdrawalId Id { get; }

    /// <summary>Gets the day it was drawn.</summary>
    public DateOnly Date { get; }

    /// <summary>Gets the amount.</summary>
    public Money Amount { get; }
}

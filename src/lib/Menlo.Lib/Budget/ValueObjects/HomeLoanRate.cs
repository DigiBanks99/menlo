namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// An interest rate a home loan uses, from the date it counts until the next one starts.
/// </summary>
public sealed class HomeLoanRate
{
    /// <summary>
    /// Makes a rate, for the budget and for EF Core hydration.
    /// </summary>
    /// <param name="countsFrom">The date it counts from.</param>
    /// <param name="percent">The percentage: 10.25 is 10.25%.</param>
    public HomeLoanRate(DateOnly countsFrom, decimal percent)
    {
        CountsFrom = countsFrom;
        Percent = percent;
    }

    /// <summary>Gets the date the rate counts from.</summary>
    public DateOnly CountsFrom { get; }

    /// <summary>Gets the percentage: 10.25 is 10.25%.</summary>
    public decimal Percent { get; }
}

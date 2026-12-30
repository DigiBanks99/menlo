namespace Menlo.Lib.Insights;

/// <summary>
/// The inflation that counts for a year.
/// </summary>
/// <param name="Percent">The percentage: 4.5 is 4.5%.</param>
/// <param name="CountsFrom">The date it counts from, which can be in an earlier year.</param>
public sealed record Inflation(decimal Percent, DateOnly CountsFrom);

/// <summary>
/// Gives the inflation that Insights compares a year with.
/// </summary>
public interface IInflationRates
{
    /// <summary>
    /// Gets the inflation on a date.
    /// </summary>
    /// <param name="date">The last day of the year's last covered month.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The latest known one, or <see langword="null"/> when there is none.</returns>
    Task<Inflation?> OnAsync(DateOnly date, CancellationToken cancellationToken);
}

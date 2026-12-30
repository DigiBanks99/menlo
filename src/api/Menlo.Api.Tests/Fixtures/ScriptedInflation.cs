using Menlo.Lib.Insights;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// Inflation that a test sets, or keeps waiting, for each year. A run of Insights asks for it before it works out a year.
/// </summary>
internal sealed class ScriptedInflation : IInflationRates
{
    /// <summary>What it answers for a year.</summary>
    public Func<int, CancellationToken, Task<Inflation?>> Answer { get; set; } =
        (year, _) => Task.FromResult<Inflation?>(new Inflation(4.5m, new DateOnly(year, 1, 1)));

    public Task<Inflation?> OnAsync(DateOnly date, CancellationToken cancellationToken) => Answer(date.Year, cancellationToken);
}

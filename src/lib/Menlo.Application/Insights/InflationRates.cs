using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Lib.Insights;

namespace Menlo.Application.Insights;

/// <summary>
/// The inflation from the global variables.
/// </summary>
/// <param name="variables">The global variables.</param>
internal sealed class InflationRates(IGlobalVariables variables) : IInflationRates
{
    /// <inheritdoc />
    public async Task<Inflation?> OnAsync(DateOnly date, CancellationToken cancellationToken) =>
        await variables.GetAsync<InflationRate>(date, cancellationToken) is { } rate
            ? new Inflation(rate.Value.Percent, rate.CountsFrom)
            : null;
}

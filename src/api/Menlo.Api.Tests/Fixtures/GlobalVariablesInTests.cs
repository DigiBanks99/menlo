using Menlo.Application.GlobalVariables;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// The global variables of the shared test database. There is one set of them, so tests that use them run one at a time:
/// mark them <c>[NotInParallel(GlobalVariablesInTests.Key)]</c>.
/// </summary>
internal static class GlobalVariablesInTests
{
    public const string Key = "GlobalVariables";

    /// <summary>Removes every value.</summary>
    public static async Task ClearAsync(IServiceProvider services)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IGlobalVariableContext>().GlobalVariableValues.ExecuteDeleteAsync();
    }

    /// <summary>Adds an interest rate.</summary>
    /// <returns>Its ID.</returns>
    public static async Task<Guid> AddInterestAsync(IServiceProvider services, decimal percent, DateOnly countsFrom)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IGlobalVariables>()
            .AddAsync(InterestRate.Create(percent).Value, countsFrom, CancellationToken.None)).Value.Value;
    }
}

using Menlo.Application.Auth;
using Menlo.Application.GlobalVariables;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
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
            .AddAsync(InterestRate.Create(percent).Value, countsFrom, CancellationToken.None)).Value.Id.Value;
    }

    /// <summary>Adds an inflation.</summary>
    /// <returns>Its ID.</returns>
    public static async Task<Guid> AddInflationAsync(IServiceProvider services, decimal percent, DateOnly countsFrom)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IGlobalVariables>()
            .AddAsync(InflationRate.Create(percent).Value, countsFrom, CancellationToken.None)).Value.Id.Value;
    }

    /// <summary>Adds a salary increase.</summary>
    /// <returns>Its ID.</returns>
    public static async Task<Guid> AddSalaryAsync(IServiceProvider services, DateOnly countsFrom, params (Guid Member, int Month, decimal Percent)[] increases)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        SalaryIncrease salary = SalaryIncrease.Create(
            [.. increases.Select(increase => MonthlyIncrease.Create(new UserId(increase.Member), increase.Month, increase.Percent).Value)]).Value;
        return (await scope.ServiceProvider.GetRequiredService<IGlobalVariables>().AddAsync(salary, countsFrom, CancellationToken.None)).Value.Id.Value;
    }

    /// <summary>The salary increase on a date, or null when there is none.</summary>
    public static async Task<SalaryIncrease?> SalaryAsync(IServiceProvider services, DateOnly on)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IGlobalVariables>().GetAsync<SalaryIncrease>(on, CancellationToken.None))?.Value;
    }

    /// <summary>Adds a member, who has signed in to Menlo.</summary>
    /// <returns>Their ID.</returns>
    public static async Task<Guid> AddMemberAsync(IServiceProvider services, string name)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IUserContext users = scope.ServiceProvider.GetRequiredService<IUserContext>();
        User user = User.Create(
            new ExternalUserId($"external-{Guid.NewGuid():N}"),
            $"{Guid.NewGuid():N}@example.com",
            name,
            new DateTimeOffset(2026, 11, 15, 8, 30, 0, TimeSpan.Zero)).Value;
        users.Users.Add(user);
        await users.SaveChangesAsync(CancellationToken.None);
        return user.Id.Value;
    }
}

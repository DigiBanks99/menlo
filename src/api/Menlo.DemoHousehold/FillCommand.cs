using Menlo.Application.Common;
using Menlo.Lib.Budget;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Menlo.DemoHousehold;

/// <summary>
/// The command that saves the tuning household in its database, as of today.
/// </summary>
internal static class FillCommand
{
    public static async Task RunAsync(string[] args)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        DemoDatabase.EnsureAllowed(builder.Environment.EnvironmentName, builder.Configuration.GetConnectionString("menlo"));

        builder.AddMenloApplication();
        builder.Services.AddScoped<DemoDatabase>();
        using IHost host = builder.Build();

        DateOnly today = BudgetCalendar.Today(host.Services.GetRequiredService<TimeProvider>().GetUtcNow());
        MadeUpHousehold household = MadeUpHousehold.Tuning(today);
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoDatabase>().FillAsync(household, builder.Environment.EnvironmentName, CancellationToken.None);

        host.Services.GetRequiredService<ILogger<DemoDatabase>>().HouseholdSaved(household.Budgets.Count, household.Payments.Count, household.Statements.Count);
    }
}

internal static partial class DemoDatabaseLog
{
    [LoggerMessage(LogLevel.Information, "Saved the made-up household: {Budgets} budgets, {Payments} payments and {Statements} statements.")]
    public static partial void HouseholdSaved(this ILogger logger, int budgets, int payments, int statements);
}

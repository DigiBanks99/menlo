using Menlo.Application.Budget;
using Menlo.Application.Common;
using Menlo.Application.Tests.Fixtures;
using Menlo.DemoHousehold;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Lib.Statements;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Tests.DemoHousehold;

/// <summary>
/// Saving the made-up household in its own database, on the same server as the other tests' database.
/// </summary>
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("DemoDatabase")]
public sealed class DemoDatabaseTests(PersistenceFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task FillingItSavesTheHousehold()
    {
        MadeUpHousehold household = MadeUpHousehold.Tuning(MadeUpHousehold.TestDate);
        await using AsyncServiceScope scope = Database(DemoDatabase.Name).CreateAsyncScope();
        await FillAsync(scope, household);

        await using AsyncServiceScope read = Database(DemoDatabase.Name).CreateAsyncScope();
        MenloDbContext db = read.ServiceProvider.GetRequiredService<MenloDbContext>();

        (await db.Budgets.CountAsync(Cancellation)).ShouldBe(5);
        (await db.Payments.CountAsync(Cancellation)).ShouldBe(household.Payments.Count);
        (await read.ServiceProvider.GetRequiredService<IGlobalVariables>().GetAsync<InflationRate>(new DateOnly(2028, 9, 30), Cancellation))
            .ShouldNotBeNull().Value.Percent.ShouldBe(4.5m);
        await ItShouldCoverTheMonthsItShould();
        await ItShouldLeadEachLineBackToTheFirstYear();

        async Task ItShouldCoverTheMonthsItShould()
        {
            StatementCoverage coverage = new(
            [
                .. (await db.Statements.Include(statement => statement.Rows).AsNoTracking().ToListAsync(Cancellation))
                    .Select(s => new StatementDays(s.MemberId, s.Layout, s.FirstDay, s.LastDay, s.IsFinished))
            ]);

            Enumerable.Range(0, 60).Select(new DateOnly(2024, 1, 1).AddMonths).Where(month => !coverage.Covers(month))
                .ShouldBe([new DateOnly(2025, 5, 1), new DateOnly(2028, 10, 1), new DateOnly(2028, 11, 1), new DateOnly(2028, 12, 1)]);
        }

        async Task ItShouldLeadEachLineBackToTheFirstYear()
        {
            Dictionary<LineId, (Line Line, int Year)> lines = [];
            for (int year = 2024; year <= 2028; year++)
            {
                BudgetAggregate budget = (await db.LoadBudgetAsync(year, Cancellation)).ShouldNotBeNull();
                foreach (Line line in budget.Lines)
                {
                    lines[line.Id] = (line, year);
                }
            }

            string newLine = household.Quiet.Single(quiet => quiet.Scenario == QuietScenario.NewLine).Line;
            foreach ((Line line, _) in lines.Values.Where(line => line.Year == 2028 && line.Line.Name != newLine))
            {
                (Line Line, int Year) first = (line, 2028);
                while (first.Line.CopiedFromLineId is { } before)
                {
                    first = lines[before];
                }

                first.Year.ShouldBe(2024);
                first.Line.Name.ShouldBe(line.Name);
            }
        }
    }

    [Test]
    public async Task FillingItTwiceLeavesOneHousehold()
    {
        foreach (MadeUpHousehold household in new[] { MadeUpHousehold.KeptApart(MadeUpHousehold.TestDate), MadeUpHousehold.Tuning(MadeUpHousehold.TestDate) })
        {
            await using AsyncServiceScope scope = Database(DemoDatabase.Name).CreateAsyncScope();
            await FillAsync(scope, household);
        }

        await using AsyncServiceScope read = Database(DemoDatabase.Name).CreateAsyncScope();
        MenloDbContext db = read.ServiceProvider.GetRequiredService<MenloDbContext>();
        MadeUpHousehold last = MadeUpHousehold.Tuning(MadeUpHousehold.TestDate);
        (await db.Users.CountAsync(Cancellation)).ShouldBe(2);
        (await db.Budgets.CountAsync(Cancellation)).ShouldBe(5);
        (await db.Payments.CountAsync(Cancellation)).ShouldBe(last.Payments.Count);
        (await db.Statements.CountAsync(Cancellation)).ShouldBe(last.Statements.Count);
        (await db.GlobalVariableValues.CountAsync(Cancellation)).ShouldBe(5);
    }

    [Test]
    [Arguments("menlo", "Development")]
    [Arguments("Menlo-Demo", "Development")]
    [Arguments("menlo-demo", "Production")]
    public async Task AnotherDatabaseOrEnvironmentIsRefused(string database, string environment)
    {
        await using AsyncServiceScope scope = Database(database).CreateAsyncScope();

        await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<DemoDatabase>()
            .FillAsync(MadeUpHousehold.Tuning(MadeUpHousehold.TestDate), environment, Cancellation));
    }

    private static Task FillAsync(AsyncServiceScope scope, MadeUpHousehold household) =>
        scope.ServiceProvider.GetRequiredService<DemoDatabase>().FillAsync(household, Environments.Development, Cancellation);

    private ServiceProvider Database(string name)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:menlo"] = fixture.ConnectionStringOf(name) });
        builder.AddMenloApplication();
        builder.Services.AddScoped<DemoDatabase>();
        return builder.Services.BuildServiceProvider();
    }
}

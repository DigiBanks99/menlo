using Menlo.Application.Common;
using Menlo.Application.Insights;
using Menlo.Application.Tests.Fixtures;
using Menlo.DemoHousehold;
using Menlo.Lib.Insights;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace Menlo.Application.Tests.Insights;

/// <summary>
/// The insights that the rules find in the made-up households, read from the database, against the lists written by hand.
/// </summary>
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("DemoDatabase")]
public sealed class MadeUpHouseholdInsightsTests(PersistenceFixture fixture)
{
    private static readonly InsightKind[] Kinds = [InsightKind.AboveInflation, InsightKind.Climbing, InsightKind.Jump, InsightKind.GoingWell];

    public static IEnumerable<Func<DateOnly, MadeUpHousehold>> Households() => [MadeUpHousehold.Tuning, MadeUpHousehold.KeptApart];

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [MethodDataSource(nameof(Households))]
    public async Task EachYearGivesExactlyTheExpectedInsights(Func<DateOnly, MadeUpHousehold> build)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);
        await using ServiceProvider services = Database();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoDatabase>().FillAsync(household, Environments.Development, Cancellation);

        HouseholdHistory history = await scope.ServiceProvider.GetRequiredService<HouseholdHistoryQuery>().ReadAsync(Cancellation);
        IInflationRates rates = scope.ServiceProvider.GetRequiredService<IInflationRates>();

        foreach (IGrouping<int, ExpectedInsight> expected in household.Expected.GroupBy(insight => household.CurrentYear - insight.YearsAgo))
        {
            Inflation? inflation = await rates.OnAsync(new DateOnly(expected.Key, 9, 30), Cancellation);

            // A line that another kind is about can be on plan too
            string[] others = [.. expected.Where(insight => !Kinds.Contains(insight.Kind)).Select(insight => insight.About)];

            string[] found =
            [
                .. InsightFinder.Find(history, inflation, expected.Key)
                    .SelectMany(story => story.Findings)
                    .Where(finding => finding.Kind != InsightKind.GoingWell || !others.Contains(finding.Line.Name))
                    .Select(finding => Describe(finding.Kind, finding.Line.Name, finding.Effect, finding.Member is { } member ? history.Members[member] : null))
                    .Order()
            ];

            found.ShouldBe(
                [.. expected.Where(insight => Kinds.Contains(insight.Kind)).Select(insight => Describe(insight.Kind, insight.About, insight.Effect, insight.Member)).Order()],
                $"in {expected.Key}");
        }
    }

    private static string Describe(InsightKind kind, string about, decimal effect, string? member) => $"{kind}: {about}, R{effect:0.00}, {member ?? "nobody"}";

    private ServiceProvider Database()
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:menlo"] = fixture.ConnectionStringOf(DemoDatabase.Name) });
        builder.AddMenloApplication();
        builder.Services.AddScoped<DemoDatabase>();
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(
            new FakeTimeProvider(new DateTimeOffset(MadeUpHousehold.TestDate, new TimeOnly(10, 0), TimeSpan.Zero))));
        return builder.Services.BuildServiceProvider();
    }
}

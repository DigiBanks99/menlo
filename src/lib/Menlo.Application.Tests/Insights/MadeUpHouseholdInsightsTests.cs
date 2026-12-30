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
    public static IEnumerable<Func<DateOnly, MadeUpHousehold>> Households() => [MadeUpHousehold.Tuning, MadeUpHousehold.KeptApart];

    // Half a percent of the income is R2 836 for the first household and R2 007 for the second
    public static IEnumerable<Func<(Func<DateOnly, MadeUpHousehold> Build, string[] Thinking, string[] Watching)>> Stories() =>
    [
        () => (
            MadeUpHousehold.Tuning,
            [
                "Food: Groceries, Take-aways",
                "Member B",
                "School fees",
                "Home: House maintenance, Electricity, Internet",
                "Medical costs",
                "Personal: Clothes, Streaming",
                "N1 TOLL PLAZA",
                "All costs"
            ],
            []),
        () => (
            MadeUpHousehold.KeptApart,
            [
                "Eating: Food shop, Coffee and lunches",
                "Member A",
                "Wellbeing: Medical aid, Dentist and pharmacy",
                "Car repairs",
                "All costs"
            ],
            [
                "Leisure: Garden, Music app",
                "CITY PARKADE",
                "House: Water, Cellphone contract"
            ])
    ];

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [MethodDataSource(nameof(Households))]
    public async Task EachYearGivesExactlyTheExpectedInsights(Func<DateOnly, MadeUpHousehold> build)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);
        await using ServiceProvider services = Database();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        (HouseholdHistory history, IInflationRates rates) = await SavedAsync(household, scope.ServiceProvider);

        foreach (IGrouping<int, ExpectedInsight> expected in household.Expected.GroupBy(insight => household.CurrentYear - insight.YearsAgo))
        {
            Inflation? inflation = await rates.OnAsync(new DateOnly(expected.Key, 9, 30), Cancellation);

            string[] found =
            [
                .. InsightFinder.Find(history, inflation, expected.Key)
                    .SelectMany(story => story.Findings)
                    .Select(finding => Describe(finding.Kind, finding.About.Name, finding.Effect, finding.Member is { } member ? history.Members[member] : null))
                    .Order()
            ];

            // An income below plan is about the member, not about the line it was made on
            found.ShouldBe(
                [
                    .. expected
                        .Select(insight => Describe(insight.Kind, insight.Kind == InsightKind.IncomeBelowPlan ? insight.Member! : insight.About, insight.Effect, insight.Member))
                        .Order()
                ],
                $"in {expected.Key}");
        }
    }

    [Test]
    [MethodDataSource(nameof(Stories))]
    public async Task WhatBelongsTogetherIsOneStoryOnTheRightTab(Func<DateOnly, MadeUpHousehold> build, string[] thinking, string[] watching)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);
        await using ServiceProvider services = Database();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        (HouseholdHistory history, IInflationRates rates) = await SavedAsync(household, scope.ServiceProvider);

        IReadOnlyList<Story> stories = InsightFinder.Find(
            history, await rates.OnAsync(history.LastCoveredDay(household.CurrentYear), Cancellation), household.CurrentYear);

        On(StoryTab.WorthThinkingAbout).ShouldBe(thinking);
        On(StoryTab.KeepAnEyeOnIt).ShouldBe(watching);

        IEnumerable<string> On(StoryTab tab) => stories.Where(story => story.Tab == tab).Select(story =>
        {
            string about = string.Join(", ", story.Findings.Select(finding => finding.About.Name));
            return story.Findings.Count == 1 ? about : $"{story.Key}: {about}";
        });
    }

    [Test]
    [MethodDataSource(nameof(Households))]
    public async Task EverySimpleSentenceSaysWhatTheModelsFactsSay(Func<DateOnly, MadeUpHousehold> build)
    {
        MadeUpHousehold household = build(MadeUpHousehold.TestDate);
        await using ServiceProvider services = Database();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        (HouseholdHistory history, IInflationRates rates) = await SavedAsync(household, scope.ServiceProvider);

        foreach (HistoryYear year in history.CoveredYears)
        {
            YearResult result = YearResult.Of(history, year, await rates.OnAsync(history.LastCoveredDay(year.Year), Cancellation));
            YearFacts facts = new(history, result);
            foreach (Story story in result.Stories)
            {
                // The meaning can be longer than the model's may be, and there can be none
                string[] meanings = story.Text.Meaning?.Split(". ") ?? ["It is so."];
                foreach (string text in meanings.Concat(story.Text.Others.SelectMany(other => other.Split(". "))))
                {
                    WrittenText simple = new(story.Text.Title, story.Text.Sentence, text, [], [.. story.Text.Options.Select(option => option.Text)]);

                    StoryCheck.Check(simple, facts.Of(story))?.Explanation.ShouldBeNull($"{story.Key} in {year.Year}: {text}");
                }
            }
        }
    }

    private static async Task<(HouseholdHistory History, IInflationRates Rates)> SavedAsync(MadeUpHousehold household, IServiceProvider services)
    {
        await services.GetRequiredService<DemoDatabase>().FillAsync(household, Environments.Development, Cancellation);
        return (await services.GetRequiredService<HouseholdHistoryQuery>().ReadAsync(Cancellation), services.GetRequiredService<IInflationRates>());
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

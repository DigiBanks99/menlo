using Menlo.Api.Ui.Insights;
using Menlo.Lib.Budget;
using Menlo.Lib.Insights;
using Menlo.Lib.Statements;
using Microsoft.AspNetCore.Http;

namespace Menlo.Api.Tests.Ui.Insights;

/// <summary>
/// What the address says, and what the panel says about inflation and when there is nothing to tell.
/// </summary>
public sealed class InsightsStoriesTests
{
    [Test]
    [Arguments("", "/insights")]
    [Arguments("?year=2028&tab=thinking&item=2", "/insights?year=2028&tab=thinking&item=2")]
    [Arguments("?year=2028&tab=well&all=true", "/insights?year=2028&tab=well&all=true")]
    [Arguments("?tab=watching&item=1&all=false", "/insights?tab=watching")]
    [Arguments("?year=last&tab=worst&item=-3&all=yes", "/insights")]
    public void TheAddressIsReadAndWrittenAndWhatItDoesNotKnowIsLeftOut(string query, string url)
    {
        DefaultHttpContext context = new();
        context.Request.QueryString = new QueryString(query);

        InsightsQuery.From(context.Request).Url().ShouldBe(url);
    }

    [Test]
    public void InflationOfTheYearItselfNeedsNoWords() =>
        Stories(new Inflation(4.5m, new DateOnly(2028, 1, 1))).Inflation.ShouldBeNull();

    [Test]
    public void InflationOfAnEarlierYearIsNamed()
    {
        InsightsStories stories = Stories(new Inflation(4.5m, new DateOnly(2027, 1, 1)));

        stories.Inflation.ShouldBe("Compared with inflation of 2027.");
        stories.NeedsInflation.ShouldBeFalse();
    }

    [Test]
    public void WithoutInflationItSaysThatItNeedsOne()
    {
        InsightsStories stories = Stories(inflation: null);

        stories.Inflation.ShouldBe("Costs aren't compared with inflation, because Menlo doesn't have a figure for it.");
        stories.NeedsInflation.ShouldBeTrue();
    }

    [Test]
    public void WithNothingInAnyTabTheFirstOneSaysWhatInsightsNeeds()
    {
        InsightsStories stories = Stories(inflation: null);

        stories.Open.Name.ShouldBe("Worth thinking about");
        stories.EmptyTitle.ShouldBe("Nothing stands out yet");
        stories.EmptyMessage.ShouldBe("Insights says what goes well after 3 covered months. To see which prices rise, it needs the same months of two years.");
    }

    private static InsightsStories Stories(Inflation? inflation)
    {
        HistoryYear year = new(2028, [], [], MemberActuals.From([]));
        HouseholdHistory history = new(new DateOnly(2028, 10, 1), [year], new StatementCoverage([]));
        YearVerdict verdict = new(2028, false, [], 0m, 0m, VarianceBand.OnPlan, [], null);
        return InsightsStories.Of(history, new YearStories(year, new YearResult(verdict, [], inflation), [], []), new InsightsQuery(2028));
    }
}

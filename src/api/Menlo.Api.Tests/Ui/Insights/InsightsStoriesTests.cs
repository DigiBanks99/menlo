using Menlo.Api.Ui.Insights;
using Menlo.Lib.Insights;
using Microsoft.AspNetCore.Http;

namespace Menlo.Api.Tests.Ui.Insights;

/// <summary>
/// What the address says, and what the panel says about inflation and when there is nothing to tell.
/// </summary>
public sealed class InsightsStoriesTests
{
    private static readonly InsightsQuery In2028 = new(2028);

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
        InsightsStories.Of([], new Inflation(4.5m, new DateOnly(2028, 1, 1)), isOver: false, In2028).Inflation.ShouldBeNull();

    [Test]
    public void InflationOfAnEarlierYearIsNamed()
    {
        InsightsStories stories = InsightsStories.Of([], new Inflation(4.5m, new DateOnly(2027, 1, 1)), isOver: false, In2028);

        stories.Inflation.ShouldBe("Compared with inflation of 2027.");
        stories.NeedsInflation.ShouldBeFalse();
    }

    [Test]
    public void WithoutInflationItSaysThatItNeedsOne()
    {
        InsightsStories stories = InsightsStories.Of([], inflation: null, isOver: false, In2028);

        stories.Inflation.ShouldBe("Costs aren't compared with inflation, because Menlo doesn't have a figure for it.");
        stories.NeedsInflation.ShouldBeTrue();
    }

    [Test]
    public void WithNothingInAnyTabTheFirstOneSaysWhatInsightsNeeds()
    {
        InsightsStories stories = InsightsStories.Of([], inflation: null, isOver: false, In2028);

        stories.Open.Name.ShouldBe("Worth thinking about");
        stories.EmptyTitle.ShouldBe("Nothing stands out yet");
        stories.EmptyMessage.ShouldBe("Insights says what goes well after 3 covered months. To see which prices rise, it needs the same months of two years.");
    }
}

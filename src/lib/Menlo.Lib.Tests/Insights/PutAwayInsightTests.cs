using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Shouldly;

namespace Menlo.Lib.Tests.Insights;

public sealed class PutAwayInsightTests
{
    [Test]
    [Arguments(500, true)]
    [Arguments(1_000, true)]
    [Arguments(1_200, true)]
    [Arguments(1_200.01, false)]
    public void AStoryStaysAwayUntilItsEffectIsMoreThanAFifthLarger(decimal now, bool hidden) =>
        PutAwayInsight.Of(2028, StoryOf("water", 1_000m)).Hides(2028, StoryOf("water", now)).ShouldBe(hidden);

    [Test]
    public void AnotherYearAndAnotherStoryAreNotAway()
    {
        PutAwayInsight insight = PutAwayInsight.Of(2028, StoryOf("water", 1_000m));

        insight.Hides(2029, StoryOf("water", 1_000m)).ShouldBeFalse();
        insight.Hides(2028, StoryOf("rent", 1_000m)).ShouldBeFalse();
    }

    [Test]
    public void PuttingItAwayAgainCountsFromTheNewEffect()
    {
        PutAwayInsight insight = PutAwayInsight.Of(2028, StoryOf("water", 1_000m));

        insight.PutAwayAgain(1_300m);

        insight.Hides(2028, StoryOf("water", 1_560m)).ShouldBeTrue();
        insight.Hides(2028, StoryOf("water", 1_561m)).ShouldBeFalse();
    }

    [Test]
    public void WhatGoesWellIsNeverAway()
    {
        Story well = StoryOf("water", 10m, StoryTab.GoingWell);

        PutAwayInsight.Of(2028, StoryOf("water", 1_000m)).Hides(2028, well).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => PutAwayInsight.Of(2028, well));
    }

    private static Story StoryOf(string key, decimal effect, StoryTab tab = StoryTab.WorthThinkingAbout) =>
        new(key, tab, effect, [], new StoryText("Water went up", "It costs more.", [], null, []));
}

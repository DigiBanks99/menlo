using Menlo.Api.Ui.Home;
using Menlo.Lib.Budget;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;

namespace Menlo.Api.Tests.Ui.Home;

public sealed class HomePageModelTests : TestFixture
{
    [Test]
    [Arguments(15, "16 days left")]
    [Arguments(29, "2 days left")]
    [Arguments(30, "1 day left")]
    [Arguments(31, "Last day")]
    public void TheHeaderSaysTheMonthAndTheDaysLeft(int day, string expected)
    {
        HomePageModel model = HomePageModel.SwitchedOff(new DateOnly(2026, 7, day));

        model.Month.ShouldBe("July 2026");
        model.DaysLeft.ShouldBe(expected);
    }

    [Test]
    [Arguments("OnPlan", "On plan", MnlTone.Success)]
    [Arguments("Better", "Better than plan", MnlTone.Info)]
    [Arguments("Worse", "Worse than plan", MnlTone.Warning)]
    [Arguments("WellWorse", "Well worse than plan", MnlTone.Error)]
    public void EachBandHasItsWordsAndItsColour(string band, string judgement, MnlTone tone)
    {
        HomeNet net = HomeNet.Of(new ExpectedNet(0, 0, VarianceBand.Parse(band), []));

        net.Judgement.ShouldBe(judgement);
        net.Tone.ShouldBe(tone);
    }

    [Test]
    [Arguments(-700, "less than planned")]
    [Arguments(700, "more than planned")]
    public void TheDifferenceIsInWords(int difference, string words) =>
        HomeNet.Of(new ExpectedNet(5_000, 5_000 + difference, VarianceBand.Worse, [])).Difference
            .ShouldBe($"{MoneyFormat.WholeRand(700)} {words}");

    [Test]
    public void LessThanHalfARandIsAsPlanned() =>
        HomeNet.Of(new ExpectedNet(5_000, 4_999.60m, VarianceBand.OnPlan, [new NetEffect("Fuel", -0.40m)])).Difference
            .ShouldBe("As planned");

    [Test]
    public void ThreeEffectsAreListedAndTheRestAreOne()
    {
        NetEffect[] effects = [new("Fuel", -900), new("Side job", 500), new("Food", -300), new("Water", -100), new("Rates", -50.50m)];
        ExpectedNet net = new(5_000, 5_000 + effects.Sum(effect => effect.Amount), VarianceBand.Worse, effects);

        ItShouldColourOnlyTheEffectsInTheDirectionOfTheDifference();

        void ItShouldColourOnlyTheEffectsInTheDirectionOfTheDifference() => HomeNet.Of(net).Effects.ShouldBe(
        [
            new MnlFigure("Fuel", MoneyFormat.WholeRand(-900), MnlTone.Warning),
            new MnlFigure("Side job", MoneyFormat.WholeRand(500), MnlTone.Neutral),
            new MnlFigure("Food", MoneyFormat.WholeRand(-300), MnlTone.Warning),
            new MnlFigure("and 2 more", MoneyFormat.WholeRand(-151), MnlTone.Warning)
        ]);
    }
}

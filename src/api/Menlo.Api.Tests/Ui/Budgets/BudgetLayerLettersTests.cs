using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The letters a planned amount shows for the layers that shaped it, and the key that explains them.
/// </summary>
public sealed class BudgetLayerLettersTests
{
    [Test]
    [Arguments(new[] { "Baseline", "Override" }, "B O", "baseline, override")]
    [Arguments(new[] { "Baseline", "YearlyChange" }, "B Y", "baseline, yearly change")]
    [Arguments(new[] { "Baseline", "YearlyChange", "ConditionalChange" }, "B Y C", "baseline, yearly change, conditional change")]
    [Arguments(new[] { "Baseline", "SeasonalVariation" }, "B S", "baseline, seasonal variation")]
    [Arguments(new[] { "Baseline", "YearlyChange", "SeasonalVariation", "Override" }, "B Y S O", "baseline, yearly change, seasonal variation, override")]
    [Arguments(new[] { "Percentage" }, "P", "percentage")]
    [Arguments(new[] { "Percentage", "Override" }, "P O", "percentage, override")]
    [Arguments(new[] { "HomeLoan" }, "L", "home loan")]
    [Arguments(new[] { "HomeLoan", "Override" }, "L O", "home loan, override")]
    [Arguments(new[] { "WorkedOut" }, "W", "worked out")]
    [Arguments(new[] { "Event" }, "E", "event")]
    [Arguments(new[] { "Override", "Baseline" }, "B O", "baseline, override")] // always in the key's order
    public void LettersNameEveryLayerThatShapedTheMonth(string[] layers, string text, string description)
    {
        BudgetLayerLetters? letters = BudgetLayerKey.LettersFor(layers);

        letters.ShouldNotBeNull();
        letters.Text.ShouldBe(text);
        letters.Description.ShouldBe(description);
    }

    [Test]
    public void ABaselineAloneShowsNoLetters() =>
        BudgetLayerKey.LettersFor(["Baseline"]).ShouldBeNull();

    [Test]
    public void AMonthNothingHasPlannedShowsNoLetters()
    {
        BudgetLayerKey.LettersFor([]).ShouldBeNull();
        BudgetLayerKey.LettersFor(null).ShouldBeNull();
    }

    [Test]
    public void ALayerWithNoLetterShowsNoLettersAndIsNotInventedFrom()
    {
        BudgetLayerKey.LettersFor(["Seasonal"]).ShouldBeNull(); // the layer is SeasonalVariation, whole
        BudgetLayerKey.LettersFor(["Baseline", "Seasonal variation"]).ShouldBeNull();
        BudgetLayerKey.LettersFor(["baseline", "override"]).ShouldBeNull(); // names match exactly
        BudgetLayerKey.LettersFor(["seasonalvariation"]).ShouldBeNull();
    }

    [Test]
    public void AMonthTheVariationDoesNotShapeShowsNoSeasonalLetter()
    {
        // June is shaped by the variation, July is not: only June carries the S
        BudgetLayerLetters? june = BudgetLayerKey.LettersFor(["Baseline", "SeasonalVariation"]);
        BudgetLayerLetters? july = BudgetLayerKey.LettersFor(["Baseline"]);

        june.ShouldNotBeNull().Text.ShouldContain("S");
        july.ShouldBeNull();
    }

    [Test]
    public void TheKeyHasOneDistinctLetterForEachLayer()
    {
        BudgetLayerKey.Entries.Select(e => e.Letter).ShouldBe(["B", "Y", "C", "S", "P", "L", "W", "E", "O"]);
        BudgetLayerKey.Entries.Select(e => e.Letter).Distinct().Count().ShouldBe(BudgetLayerKey.Entries.Count);
        BudgetLayerKey.Entries.ShouldAllBe(e => e.Meaning.Length > 0 && e.Name.Length > 0);
    }

    [Test]
    public void AWorkedOutMonthNamesWhatItFollowsInItsDetails()
    {
        BudgetLayerLetters? letters = BudgetLayerKey.LettersFor(["Percentage"], "10% of Net pay");

        letters.ShouldNotBeNull().Detail.ShouldBe("Percentage: 10% of Net pay");
        BudgetLayerKey.LettersFor(["Baseline", "Override"], "10% of Net pay")!.Detail.ShouldBeNull();
    }

    [Test]
    public void TheRowCarriesTheLettersOfEachMonthAndNoneForPlainMonths()
    {
        PlanLineDto line = new(
            Guid.NewGuid(),
            "Rates",
            LineDirection.Expense,
            [.. Enumerable.Repeat(2200m, 12)],
            26400m,
            MonthLayers:
            [
                .. Enumerable.Range(1, 12).Select(month => new PlanMonthDto(
                    month,
                    month == 9 ? ["Baseline", "Override"] : ["Baseline"],
                    month == 9 ? 2200m : null))
            ]);

        BudgetLineRow row = BudgetLineRow.From(line, "top");

        row.Layers.Count.ShouldBe(12);
        row.Layers[8]!.Text.ShouldBe("B O");
        row.Layers.Where((letters, index) => index != 8).ShouldAllBe(letters => letters == null);
    }

    [Test]
    public void TheRowCarriesTheSeasonalLetterOnlyInTheMonthsTheVariationShapes()
    {
        PlanLineDto line = new(
            Guid.NewGuid(),
            "Electricity",
            LineDirection.Expense,
            [.. Enumerable.Repeat(1000m, 12)],
            12000m,
            MonthLayers:
            [
                .. Enumerable.Range(1, 12).Select(month => new PlanMonthDto(
                    month,
                    month is 6 or 7 or 8 ? ["Baseline", "SeasonalVariation"] : ["Baseline"],
                    null))
            ]);

        BudgetLineRow row = BudgetLineRow.From(line, "top");

        row.Layers.Select((letters, index) => (letters, month: index + 1))
            .Where(x => x.letters is not null)
            .Select(x => x.month)
            .ShouldBe([6, 7, 8]);
        row.Layers[5]!.Text.ShouldBe("B S");
        row.Layers[5]!.Description.ShouldBe("baseline, seasonal variation");
        row.Layers[4].ShouldBeNull();
        row.Layers[8].ShouldBeNull();
    }

    [Test]
    public void ARowWithoutLayersShowsNoLetters()
    {
        PlanLineDto line = new(Guid.NewGuid(), "Rates", LineDirection.Expense, [.. Enumerable.Repeat(0m, 12)], 0m);

        BudgetLineRow.From(line, "top").Layers.ShouldAllBe(letters => letters == null);
    }
}

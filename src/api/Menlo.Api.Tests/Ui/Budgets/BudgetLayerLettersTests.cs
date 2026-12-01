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
        BudgetLayerKey.LettersFor(["SeasonalVariation"]).ShouldBeNull();
        BudgetLayerKey.LettersFor(["Baseline", "SeasonalVariation"]).ShouldBeNull();
        BudgetLayerKey.LettersFor(["baseline", "override"]).ShouldBeNull(); // names match exactly
    }

    [Test]
    public void TheKeyHasOneDistinctLetterForEachLayer()
    {
        BudgetLayerKey.Entries.Select(e => e.Letter).ShouldBe(["B", "Y", "C", "E", "O"]);
        BudgetLayerKey.Entries.Select(e => e.Letter).Distinct().Count().ShouldBe(BudgetLayerKey.Entries.Count);
        BudgetLayerKey.Entries.ShouldAllBe(e => e.Meaning.Length > 0 && e.Name.Length > 0);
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
    public void ARowWithoutLayersShowsNoLetters()
    {
        PlanLineDto line = new(Guid.NewGuid(), "Rates", LineDirection.Expense, [.. Enumerable.Repeat(0m, 12)], 0m);

        BudgetLineRow.From(line, "top").Layers.ShouldAllBe(letters => letters == null);
    }
}

using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// What the "In the same months every year" form shows, and the rise or fall it shares with the yearly change form.
/// </summary>
public sealed class BudgetAdjustSeasonalFormModelTests
{
    private const int Year = 2027;
    private static readonly DateOnly July = new(Year, 7, 1);

    private static PlanLineDto Line(params SeasonalVariationDto[] variations) =>
        new(Guid.NewGuid(), "Power", LineDirection.Expense, new decimal[12], 0, SeasonalVariations: variations);

    private static SeasonalVariationDto Variation(int[] months, decimal? percent = null, decimal? amount = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), months, percent, amount, []);

    [Test]
    [Arguments(new[] { 6 }, "June")]
    [Arguments(new[] { 12, 1 }, "January and December")]
    [Arguments(new[] { 8, 6, 7 }, "June, July and August")]
    [Arguments(new int[0], "")]
    public void MonthsAreNamedInTheOrderOfTheYear(int[] months, string named) =>
        BudgetAdjustSeasonalFormModel.MonthList(months).ShouldBe(named);

    [Test]
    public void OnlyMonthsThatWereSentAreTickedAndAValueThatIsNotAMonthTicksNothing()
    {
        BudgetAdjustSeasonalFormModel model = BudgetAdjustSeasonalFormModel.For(Year, Line(), July, ["6", "13", "June", "", "06"]);

        model.Months.Count.ShouldBe(12);
        model.Months.Where(m => m.Checked).Select(m => m.Value).ShouldBe(["6"]);
        model.Months.Select(m => m.Label).First().ShouldBe("January");
        model.Months.Select(m => m.Label).Last().ShouldBe("December");
    }

    [Test]
    public void AFreshFormTicksNothingAndOffersAPercentageFirst()
    {
        BudgetAdjustSeasonalFormModel model = BudgetAdjustSeasonalFormModel.For(Year, Line(), July);

        model.Months.ShouldAllBe(m => !m.Checked);
        model.Kind.ShouldBe("percent");
        model.Value.ShouldBeEmpty();
        model.Message.ShouldBeNull();
        model.Errors.IsValid.ShouldBeTrue();
        model.Variations.ShouldBeEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("fraction")]
    public void AKindThatIsNeitherFallsBackToAPercentage(string? kind) =>
        BudgetAdjustSeasonalFormModel.For(Year, Line(), July, kind: kind).Kind.ShouldBe("percent");

    [Test]
    public void TheHintNamesTheFirstOpenMonthOnlyWhenSomeMonthsAreFrozen()
    {
        BudgetAdjustSeasonalFormModel midYear = BudgetAdjustSeasonalFormModel.For(Year, Line(), July);
        BudgetAdjustSeasonalFormModel january = BudgetAdjustSeasonalFormModel.For(Year, Line(), new DateOnly(Year, 1, 1));
        BudgetAdjustSeasonalFormModel yearBefore = BudgetAdjustSeasonalFormModel.For(Year, Line(), new DateOnly(Year - 1, 11, 1));

        midYear.MonthsHint.ShouldContain("Months before July keep their amounts this year");
        january.MonthsHint.ShouldBe("Other months keep their baseline.");
        yearBefore.MonthsHint.ShouldBe("Other months keep their baseline.");
    }

    [Test]
    public void AFrozenYearHasAMessageInsteadOfAForm()
    {
        BudgetAdjustSeasonalFormModel model = BudgetAdjustSeasonalFormModel.For(Year, Line(), new DateOnly(Year + 1, 1, 1));

        model.Message.ShouldBe($"Every month of {Year} is frozen: its plan can no longer change.");
    }

    [Test]
    public void VariationsAreListedByTheirEarliestMonthWithTheirRateAndARemoveAddress()
    {
        SeasonalVariationDto winter = Variation([6, 7, 8], percent: 25m);
        SeasonalVariationDto summer = Variation([12, 1], amount: -200m);
        PlanLineDto line = Line(winter, summer);

        BudgetAdjustSeasonalFormModel model = BudgetAdjustSeasonalFormModel.For(Year, line, July);

        model.Variations.Select(v => v.MonthNames).ShouldBe(["January and December", "June, July and August"]);
        model.Variations.Select(v => v.Rate).ShouldBe(["−R\u00a0200.00", "+25%"]);
        model.Variations[1].RemoveUrl.ShouldBe($"/budgets/{Year}/lines/{line.Id}/adjust/seasonal/{winter.Id}");
        model.Variations[1].RemoveLabel.ShouldBe("Remove the seasonal variation in June, July and August");
    }

    [Test]
    [Arguments(10, null, "+10%")]
    [Arguments(-5, null, "-5%")]
    [Arguments(0, null, "0%")]
    [Arguments(null, 150, "+R\u00a0150.00")]
    [Arguments(null, -1150.5, "−R\u00a01\u00a0150.50")]
    public void ARateShowsItsSignAndItsKind(double? percent, double? amount, string shown) =>
        BudgetAdjustRate.Format((decimal?)percent, (decimal?)amount).ShouldBe(shown);

    [Test]
    public void APercentageIsReadAsAPercentageAndAnAmountAsAnAmount()
    {
        (decimal? percent, decimal? none, FormErrors errors) = BudgetAdjustRate.Parse("percent", "-100", FormErrors.None);
        (decimal? noPercent, decimal? amount, FormErrors amountErrors) = BudgetAdjustRate.Parse("amount", "-500", FormErrors.None);

        percent.ShouldBe(-100m);
        none.ShouldBeNull();
        errors.IsValid.ShouldBeTrue();
        noPercent.ShouldBeNull();
        amount.ShouldBe(-500m);
        amountErrors.IsValid.ShouldBeTrue();
    }

    [Test]
    [Arguments("percent", "-100.01", "value", "A percentage can't be below -100")]
    [Arguments("percent", "ten", "value", "Enter a percentage")]
    [Arguments("amount", "", "value", "Enter an amount in rand")]
    [Arguments("", "10", "kind", "Choose whether the change is a percentage or an amount.")]
    [Arguments("PERCENT", "10", "kind", "Choose whether the change is a percentage or an amount.")]
    public void AWrongKindOrValueIsRefusedOnItsFieldAndGivesNoRate(string kind, string value, string field, string message)
    {
        (decimal? percent, decimal? amount, FormErrors errors) = BudgetAdjustRate.Parse(kind, value, FormErrors.None);

        percent.ShouldBeNull();
        amount.ShouldBeNull();
        errors.IsValid.ShouldBeFalse();
        errors.For(field)!.ShouldContain(message);
    }

    [Test]
    public void ParsingKeepsErrorsAlreadyFound()
    {
        (_, _, FormErrors errors) = BudgetAdjustRate.Parse("percent", "10", FormErrors.None.Add("months", "Choose at least one month."));

        errors.For("months").ShouldBe("Choose at least one month.");
        errors.IsValid.ShouldBeFalse();
    }
}

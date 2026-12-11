using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Http;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// How the budget page reads its URL and turns a year and the current month into what it shows.
/// </summary>
public sealed class BudgetPageModelTests
{
    private static readonly DateOnly July2026 = new(2026, 7, 1);

    [Test]
    public void TheCurrentYearIsShownInJuly()
    {
        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026);

        ItShouldFreezeJanuaryToJune();
        ItShouldMarkJulyAsTheCurrentMonth();
        ItShouldLeaveAugustToDecemberAhead();
        ItShouldEndWithTheYear();

        void ItShouldFreezeJanuaryToJune() => model.Months.Take(6).ShouldAllBe(m => m.State == "frozen" && m.StateLabel == "Frozen");

        void ItShouldMarkJulyAsTheCurrentMonth() => model.Months[6].ShouldSatisfyAllConditions(
            m => m.Name.ShouldBe("Jul"),
            m => m.FullName.ShouldBe("July 2026"),
            m => m.State.ShouldBe("current"),
            m => m.StateLabel.ShouldBe("This month"),
            m => m.AriaCurrent.ShouldBe("date"));

        void ItShouldLeaveAugustToDecemberAhead() => model.Months.Skip(7).ShouldAllBe(m => m.State == "ahead" && m.StateLabel == null && m.AriaCurrent == null);

        void ItShouldEndWithTheYear() => model.ShouldSatisfyAllConditions(
            m => m.Months.Count.ShouldBe(12),
            m => m.YearTile.Name.ShouldBe("Year"));
    }

    [Test]
    [Arguments(2025, 12, 0)]
    [Arguments(2027, 0, 0)]
    public void AYearOtherThanTheCurrentOneIsShown(int year, int frozen, int current)
    {
        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(year), exists: true, July2026);

        ItShouldFreezeOnlyMonthsBeforeTheCurrentMonth();
        ItShouldMarkNoCurrentMonth();

        void ItShouldFreezeOnlyMonthsBeforeTheCurrentMonth() => model.Months.Count(m => m.State == "frozen").ShouldBe(frozen);

        void ItShouldMarkNoCurrentMonth() => model.Months.Count(m => m.IsCurrent).ShouldBe(current);
    }

    [Test]
    public void AYearWithNoBudgetIsShown()
    {
        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2027), exists: false, July2026);

        ItShouldOfferToCreateIt();
        ItShouldStillLinkToTheYearsEitherSide();

        void ItShouldOfferToCreateIt() => model.Offer.ShouldSatisfyAllConditions(
            o => o.Action.ShouldBe("/budgets"),
            o => o.Year.ShouldBe("2027"),
            o => o.Label.ShouldBe("Create the 2027 budget"));

        void ItShouldStillLinkToTheYearsEitherSide() => model.YearNav.ShouldSatisfyAllConditions(
            n => n.PreviousUrl.ShouldBe("/budgets?year=2026"),
            n => n.NextUrl.ShouldBe("/budgets?year=2028"),
            n => n.ThisYearUrl.ShouldBe("/budgets?year=2026"));
    }

    [Test]
    public void TheTitleLinksToThePreviousAndNextYearsKeepingTheView()
    {
        BudgetQuery query = new(2026, Panel: "triggers", Month: 3, View: "household");

        BudgetYearNavModel nav = BudgetPageModel.Create(query, exists: true, July2026).YearNav;

        nav.ShouldSatisfyAllConditions(
            n => n.PreviousUrl.ShouldBe("/budgets?year=2025&view=household"),
            n => n.NextUrl.ShouldBe("/budgets?year=2027&view=household"));
    }

    [Test]
    public void ThisYearIsOfferedOnlyWhileAnotherYearIsShown()
    {
        BudgetYearNavModel current = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026).YearNav;
        BudgetYearNavModel earlier = BudgetPageModel.Create(new BudgetQuery(2024, View: "household"), exists: true, July2026).YearNav;

        current.ThisYearUrl.ShouldBeNull();
        earlier.ThisYearUrl.ShouldBe("/budgets?year=2026&view=household");
    }

    [Test]
    public void ABudgetHasCategories()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
        CategoryDto[] categories =
        [
            new(home, "Home", null, [new(water, "Water", home, [])]),
            new(Guid.NewGuid(), "Insurance", null, [])
        ];

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, categories);

        ItShouldListEachCategoryFollowedByItsSubcategories();
        ItShouldLetOnlyATopLevelCategoryTakeASubcategory();
        ItShouldOfferTheTopLevelCategoriesAsParents();
        ItShouldReloadTheFrameAtTheSameAddress();

        void ItShouldListEachCategoryFollowedByItsSubcategories() => model.Rows
            .Select(r => (r.Name, r.Level))
            .ShouldBe([("Home", "top"), ("Water", "child"), ("Insurance", "top")]);

        void ItShouldLetOnlyATopLevelCategoryTakeASubcategory() => model.Rows
            .Select(r => r.AddChildUrl)
            .ShouldBe([$"/budgets/2026/categories/new?parentId={home}", null, $"/budgets/2026/categories/new?parentId={model.Rows[2].Id}"]);

        void ItShouldOfferTheTopLevelCategoriesAsParents() => model.AddCategory.Parents
            .Select(p => p.Label)
            .ShouldBe(["Home", "Insurance"]);

        void ItShouldReloadTheFrameAtTheSameAddress() => model.Url.ShouldBe("/budgets?year=2026");
    }

    [Test]
    public void ABudgetHasLinesWithPlannedAmounts()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
        Guid salary = Guid.NewGuid();
        CategoryDto[] categories =
        [
            new(home, "Home", null, [new(water, "Water", home, [])]),
            new(salary, "Salary", null, [])
        ];
        decimal[] fromMarch = [0, 0, 2200, 2200, 2200, 2200, 2200, 2200, 2200, 2200, 2200, 2200];
        decimal[] allYear = [.. Enumerable.Repeat(45000m, 12)];
        PlanDto plan = new(2026,
        [
            new(home, "Home", null, false, []),
            new(water, "Water", home, true, [new(Guid.NewGuid(), "Municipal water", LineDirection.Expense, fromMarch, 22000m)]),
            new(salary, "Salary", null, true, [new(Guid.NewGuid(), "Pay", LineDirection.Income, allYear, 540000m)])
        ]);

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, categories, plan: plan);
        BudgetLineRow waterLine = model.Rows[1].Lines.ShouldHaveSingleItem();
        BudgetLineRow pay = model.Rows[2].Lines.ShouldHaveSingleItem();

        ItShouldPutEachLineUnderItsCategory();
        ItShouldShowTwelveFormattedMonthsAndTheYear();
        ItShouldIndentALineByItsCategorysLevel();
        ItShouldMarkOnlyIncome();

        void ItShouldPutEachLineUnderItsCategory()
        {
            model.Rows[0].Lines.ShouldBeEmpty();
            waterLine.Name.ShouldBe("Municipal water");
            pay.Name.ShouldBe("Pay");
        }

        void ItShouldShowTwelveFormattedMonthsAndTheYear()
        {
            waterLine.Months.ShouldBe(["R\u00a00.00", "R\u00a00.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00"]);
            waterLine.Total.ShouldBe("R\u00a022\u00a0000.00");
            pay.Total.ShouldBe("R\u00a0540\u00a0000.00");
        }

        void ItShouldIndentALineByItsCategorysLevel() => (waterLine.Under, pay.Under).ShouldBe(("child", "top"));

        void ItShouldMarkOnlyIncome()
        {
            (waterLine.Direction, waterLine.DirectionLabel).ShouldBe(("expense", null));
            (pay.Direction, pay.DirectionLabel).ShouldBe(("income", "Income"));
        }
    }

    [Test]
    public void ABudgetHasNoPlanLoaded()
    {
        CategoryDto[] categories = [new(Guid.NewGuid(), "Insurance", null, [])];

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, categories);

        model.Rows.ShouldHaveSingleItem().Lines.ShouldBeEmpty();
    }

    [Test]
    public void ASideRailSectionIsOpen()
    {
        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026, "triggers"), exists: true, July2026);

        ItShouldShowTheSection();
        ItShouldMarkItsIconAsExpanded();
        ItShouldLinkItsIconToClosingIt();
        ItShouldLinkTheOtherIconsToOpeningThem();

        void ItShouldShowTheSection() => model.ShouldSatisfyAllConditions(
            m => m.OpenSection.ShouldNotBeNull().Section.Label.ShouldBe("Triggers"),
            m => m.RailState.ShouldBe("open"),
            m => m.CloseUrl.ShouldBe("/budgets?year=2026"));

        void ItShouldMarkItsIconAsExpanded() => model.OpenSection!.ShouldSatisfyAllConditions(
            i => i.Expanded.ShouldBe("true"),
            i => i.Controls.ShouldBe(BudgetRail.PanelId));

        void ItShouldLinkItsIconToClosingIt() => model.OpenSection!.ToggleUrl.ShouldBe("/budgets?year=2026");

        void ItShouldLinkTheOtherIconsToOpeningThem() => model.Rail
            .Where(i => !i.IsOpen)
            .ShouldAllBe(i => i.ToggleUrl == $"/budgets?year=2026&panel={i.Section.Key}" && i.Expanded == "false" && i.Controls == null);
    }

    [Test]
    public void TheSideRailIsClosed()
    {
        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026);

        ItShouldListEverySectionInOrder();
        ItShouldShowNoSection();

        void ItShouldListEverySectionInOrder() => model.Rail.Select(i => i.Section.Label).ShouldBe(
            ["Payments", "Set-up checklist", "Proposals", "Triggers", "Year tools", "Who it is for", "How to read the grid"]);

        void ItShouldShowNoSection() => model.ShouldSatisfyAllConditions(
            m => m.OpenSection.ShouldBeNull(),
            m => m.RailState.ShouldBe("closed"));
    }

    [Test]
    [Arguments("?year=2031&panel=key", 2031, "key")]
    [Arguments("", 2026, null)]
    [Arguments("?year=next&panel=nothing", 2026, null)]
    [Arguments("?year=0", 2026, null)]
    [Arguments("?year=10000", 2026, null)]
    [Arguments("?year=-5", 2026, null)]
    [Arguments("?year=2031&edit=not-a-category", 2031, null)]
    public void TheAddressIsRead(string queryString, int year, string? panel)
    {
        DefaultHttpContext context = new();
        context.Request.QueryString = new QueryString(queryString);

        BudgetQuery query = BudgetQuery.From(context.Request, currentYear: 2026);

        ItShouldFallBackToTheCurrentYearAndAClosedRail();

        void ItShouldFallBackToTheCurrentYearAndAClosedRail() => query.ShouldBe(new BudgetQuery(year, panel));
    }

    [Test]
    public void TheAddressHasACategorysFormOpen()
    {
        Guid water = Guid.NewGuid();
        DefaultHttpContext context = new();
        context.Request.QueryString = new QueryString($"?year=2026&panel=key&edit={water}");

        BudgetQuery query = BudgetQuery.From(context.Request, currentYear: 2026);

        ItShouldReadTheCategory();
        ItShouldKeepItInTheAddress();
        ItShouldCloseItWhenItIsToggledAgain();

        void ItShouldReadTheCategory() => query.ShouldBe(new BudgetQuery(2026, "key", water));

        void ItShouldKeepItInTheAddress() => query.Url().ShouldBe($"/budgets?year=2026&panel=key&edit={water}");

        void ItShouldCloseItWhenItIsToggledAgain() => query.ToggleEdit(water).ShouldBe("/budgets?year=2026&panel=key");
    }

    [Test]
    public void ACategorysFormIsOpen()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
        Guid salary = Guid.NewGuid();
        Guid municipal = Guid.NewGuid();
        Guid pay = Guid.NewGuid();
        decimal[] fromAugust = [0, 0, 0, 0, 0, 0, 0, 2200, 2200, 2200, 2200, 2200];
        CategoryDto[] categories =
        [
            new(home, "Home", null, [new CategoryDto(water, "Water", home, [])]),
            new(salary, "Salary", null, [])
        ];
        PlanDto plan = new(2026,
        [
            new(home, "Home", null, false, []),
            new(water, "Water", home, false, [new PlanLineDto(municipal, "Municipal water", LineDirection.Expense, fromAugust, 11000)]),
            new(salary, "Salary", null, false, [new PlanLineDto(pay, "Pay", LineDirection.Income, new decimal[12], 0)])
        ]);

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026, Edit: water), exists: true, July2026, categories, plan: plan);
        BudgetCategoryRow[] rows = [.. model.Rows];
        BudgetPlanFormModel form = rows[1].Form!;

        ItShouldOfferAFormToEveryCategory();
        ItShouldOpenOnlyTheFormInTheAddress();
        ItShouldOfferTheMonthsFromThisMonthToDecember();
        ItShouldShowEachLinesAmountInThisMonth();
        ItShouldCloseToThePageWithoutIt();

        void ItShouldOfferAFormToEveryCategory() => rows.Select(r => r.EditUrl).ShouldBe(
            [$"/budgets?year=2026&edit={home}", "/budgets?year=2026", $"/budgets?year=2026&edit={salary}"]);

        void ItShouldOpenOnlyTheFormInTheAddress() => rows.ShouldSatisfyAllConditions(
            r => r.Select(row => row.Expanded).ShouldBe(["false", "true", "false"]),
            r => r[1].EditLabel.ShouldBe("Close the form of Water"),
            r => r[2].EditLabel.ShouldBe("Edit Salary"));

        void ItShouldOfferTheMonthsFromThisMonthToDecember() => form.ShouldSatisfyAllConditions(
            f => f.Months.Select(m => m.Label).ShouldBe(["July 2026", "August 2026", "September 2026", "October 2026", "November 2026", "December 2026"]),
            f => f.FromMonth.ShouldBe("7"),
            f => f.CanSave.ShouldBeTrue());

        void ItShouldShowEachLinesAmountInThisMonth() => form.Lines.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            l => l.Name.ShouldBe("Municipal water"),
            l => l.Amount.ShouldBe(0m),
            l => l.Text.ShouldBeNull());

        void ItShouldCloseToThePageWithoutIt() => form.ShouldSatisfyAllConditions(
            f => f.CancelUrl.ShouldBe("/budgets?year=2026"),
            f => f.Action.ShouldBe($"/budgets/2026/categories/{water}/commits"),
            f => f.RefreshUrl.ShouldBe($"/budgets/2026/categories/{water}/commits/form"));
    }

    [Test]
    public void ACategorysFormHasNothingToSave()
    {
        PlanCategoryDto empty = new(Guid.NewGuid(), "Insurance", null, false, []);
        PlanCategoryDto withLine = empty with
        {
            Lines = [new PlanLineDto(Guid.NewGuid(), "Car", LineDirection.Expense, new decimal[12], 0)]
        };

        BudgetPlanFormModel noLines = BudgetPlanFormModel.For(new BudgetQuery(2026), empty, July2026);
        BudgetPlanFormModel pastYear = BudgetPlanFormModel.For(new BudgetQuery(2025), withLine, July2026);
        BudgetPlanFormModel laterYear = BudgetPlanFormModel.For(new BudgetQuery(2027), withLine, July2026, fromMonth: 3);

        ItShouldSayACategoryWithNoLinesHasNothingToSave();
        ItShouldSayAPastYearIsFrozen();
        ItShouldOfferEveryMonthOfALaterYear();

        void ItShouldSayACategoryWithNoLinesHasNothingToSave() => noLines.ShouldSatisfyAllConditions(
            f => f.CanSave.ShouldBeFalse(),
            f => f.Message.ShouldBe("Insurance has no lines yet. Add one, then set its amount here."));

        void ItShouldSayAPastYearIsFrozen() => pastYear.ShouldSatisfyAllConditions(
            f => f.CanSave.ShouldBeFalse(),
            f => f.Months.ShouldBeEmpty(),
            f => f.FromMonth.ShouldBeEmpty(),
            f => f.Message.ShouldBe("Every month of 2025 is frozen: its plan can no longer change."));

        void ItShouldOfferEveryMonthOfALaterYear() => laterYear.ShouldSatisfyAllConditions(
            f => f.Months.Count.ShouldBe(12),
            f => f.FromMonth.ShouldBe("3"));
    }

    [Test]
    public void TheNextCategoryToSetUpIsFound()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
        Guid insurance = Guid.NewGuid();
        Guid salary = Guid.NewGuid();
        PlanDto plan = new(2026,
        [
            new(home, "Home", null, false, []),
            new(water, "Water", home, true, []),
            new(insurance, "Insurance", null, true, []),
            new(salary, "Salary", null, false, [])
        ]);
        PlanDto allSetUp = plan with { Categories = [.. plan.Categories.Select(c => c with { IsSetUp = true })] };

        ItShouldSkipTheCategoriesSetUpAndThoseWithSubcategories();
        ItShouldStartAgainFromTheTop();
        ItShouldFindNoneWhenEveryOtherIsSetUp();

        void ItShouldSkipTheCategoriesSetUpAndThoseWithSubcategories() => BudgetPlanFormModel.NextToSetUp(plan, water).ShouldBe(salary);

        void ItShouldStartAgainFromTheTop() =>
            BudgetPlanFormModel.NextToSetUp(plan with { Categories = [.. plan.Categories.Select(c => c.Id == water ? c with { IsSetUp = false } : c)] }, salary)
                .ShouldBe(water);

        void ItShouldFindNoneWhenEveryOtherIsSetUp() => BudgetPlanFormModel.NextToSetUp(allSetUp, water).ShouldBeNull();
    }

    [Test]
    public void TheChecklistCountsTheCategoriesThatHoldLines()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
        Guid rates = Guid.NewGuid();
        Guid insurance = Guid.NewGuid();
        Guid salary = Guid.NewGuid();
        PlanDto plan = new(2026,
        [
            new(home, "Home", null, false, []),
            new(rates, "Rates", home, false, []),
            new(water, "Water", home, true, []),
            new(insurance, "Insurance", null, false, []),
            new(salary, "Salary", null, true, [])
        ]);
        BudgetQuery query = new(2026, BudgetRailSection.ChecklistKey, insurance);

        BudgetChecklistModel checklist = BudgetPageModel.Create(query, exists: true, July2026, plan: plan)
            .Rail.Single(item => item.Section.Key == BudgetRailSection.ChecklistKey).Checklist!;

        ItShouldCountOnlyCategoriesWithNoSubcategories();
        ItShouldListThoseNotSetUpInTheGridsOrder();
        ItShouldOpenEachOnesFormAndKeepTheChecklistOpen();
        ItShouldMarkTheOneWhoseFormIsOpen();

        void ItShouldCountOnlyCategoriesWithNoSubcategories() => checklist.ShouldSatisfyAllConditions(
            c => c.Summary.ShouldBe("2 of 4 set up"),
            c => c.Percent.ShouldBe(50m),
            c => c.Message.ShouldBeNull());

        void ItShouldListThoseNotSetUpInTheGridsOrder() => checklist.Items.Select(i => i.Name).ShouldBe(["Rates", "Insurance"]);

        void ItShouldOpenEachOnesFormAndKeepTheChecklistOpen() =>
            checklist.Items[0].Url.ShouldBe($"/budgets?year=2026&panel=checklist&edit={rates}");

        void ItShouldMarkTheOneWhoseFormIsOpen() => checklist.Items.Select(i => i.IsOpen).ShouldBe([false, true]);
    }

    [Test]
    public void TheChecklistSaysWhenNothingIsLeft()
    {
        Guid salary = Guid.NewGuid();
        PlanDto setUp = new(2026, [new(salary, "Salary", null, true, [])]);

        BudgetChecklistModel done = BudgetChecklistModel.For(new BudgetQuery(2026), setUp);
        BudgetChecklistModel empty = BudgetChecklistModel.For(new BudgetQuery(2026), new PlanDto(2026, []));

        ItShouldSayEveryCategoryIsSetUp();
        ItShouldSayThereAreNoCategoriesYet();
        ItShouldGiveOnlyTheChecklistSectionAChecklist();

        void ItShouldSayEveryCategoryIsSetUp() => done.ShouldSatisfyAllConditions(
            c => c.Summary.ShouldBe("1 of 1 set up"),
            c => c.Percent.ShouldBe(100m),
            c => c.Items.ShouldBeEmpty(),
            c => c.Message.ShouldBe("Every category is set up."));

        void ItShouldSayThereAreNoCategoriesYet() => empty.ShouldSatisfyAllConditions(
            c => c.Summary.ShouldBe("0 of 0 set up"),
            c => c.Percent.ShouldBe(0m),
            c => c.Message.ShouldBe("No categories yet. Add one in Year tools, then plan its lines."));

        void ItShouldGiveOnlyTheChecklistSectionAChecklist() =>
            BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, plan: setUp).Rail
                .Where(item => item.Checklist is not null)
                .Select(item => item.Section.Key)
                .ShouldBe([BudgetRailSection.ChecklistKey]);
    }

    // ---- Nets ----

    // Amounts are grouped with a non-breaking space
    private static string Money(decimal amount) => Menlo.Ui.Utilities.MoneyFormat.Rand(amount);

    private static PlanLineDto Line(LineDirection direction, decimal amount, decimal? stored = null) =>
        new(
            Guid.NewGuid(),
            "Line",
            direction,
            [.. Enumerable.Repeat(amount, 12)],
            amount * 12,
            StoredMonths: stored is { } was ? [.. Enumerable.Repeat(was, 12)] : null);

    private static PlanDto Plan(params PlanLineDto[] lines) =>
        new(2026, [new PlanCategoryDto(Guid.NewGuid(), "Home", null, true, lines)]);

    [Test]
    public void AMonthsNetIsIncomeLessExpenses()
    {
        PlanDto plan = Plan(Line(LineDirection.Income, 5000m), Line(LineDirection.Expense, 1200m), Line(LineDirection.Expense, 300m));

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, plan: plan);

        model.Months.ShouldAllBe(m => m.Net == Money(3500m) && m.WasNet == null && m.Sign == "positive");
        model.YearTile.Net.ShouldBe(Money(42000m));
    }

    [Test]
    public void ANetBelowZeroIsNegative()
    {
        PlanDto plan = Plan(Line(LineDirection.Income, 800m), Line(LineDirection.Expense, 1300m));

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, plan: plan);

        model.Months[0].Net.ShouldBe(Money(-500m));
        model.Months[0].Sign.ShouldBe("negative");
    }

    [Test]
    public void APreviewedNetShowsTheStoredNetAsWhatItWas()
    {
        PlanDto plan = Plan(Line(LineDirection.Income, 5000m), Line(LineDirection.Expense, 1200m, stored: 1000m));

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, plan: plan);

        model.Months[6].ShouldSatisfyAllConditions(
            m => m.Net.ShouldBe(Money(3800m)),
            m => m.WasNet.ShouldBe(Money(4000m)));
        model.YearTile.WasNet.ShouldBe(Money(48000m));
    }

    [Test]
    public void ANetThePreviewLeavesAloneShowsNoWasNet()
    {
        PlanDto plan = Plan(Line(LineDirection.Income, 5000m), Line(LineDirection.Expense, 1000m, stored: 1000m));

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, plan: plan);

        model.Months.ShouldAllBe(m => m.WasNet == null);
        model.YearTile.WasNet.ShouldBeNull();
    }

    [Test]
    public void NoNetsAreShownWhileThePlanHasNoLines()
    {
        BudgetPageModel none = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026);
        BudgetPageModel empty = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, plan: Plan());

        none.Months.ShouldAllBe(m => m.Net == null);
        empty.Months.ShouldAllBe(m => m.Net == null);
        empty.YearTile.Net.ShouldBeNull();
    }

    [Test]
    public void TheFormsAreFilledFromTheFormPlanWhenThereIsOne()
    {
        Guid categoryId = Guid.NewGuid();
        PlanLineDto previewed = Line(LineDirection.Expense, 1200m, stored: 1000m);
        PlanLineDto stored = Line(LineDirection.Expense, 1000m);
        CategoryDto[] categories = [new(categoryId, "Home", null, [])];
        PlanDto preview = new(2026, [new PlanCategoryDto(categoryId, "Home", null, true, [previewed])]);
        PlanDto plan = new(2026, [new PlanCategoryDto(categoryId, "Home", null, true, [stored])]);

        BudgetPageModel model = BudgetPageModel.Create(
            new BudgetQuery(2026, Edit: categoryId), exists: true, July2026, categories, plan: preview, formPlan: plan);

        model.Rows.Single().Lines.Single().Months[0].ShouldBe(Money(1200m));
        model.Rows.Single().Form!.Lines.Single().Amount.ShouldBe(1000m);
    }

    [Test]
    public void CategoriesAreFoldedUntilTheAddressOpensThem()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
        Guid salary = Guid.NewGuid();
        CategoryDto[] categories =
        [
            new(home, "Home", null, [new CategoryDto(water, "Water", home, [])]),
            new(salary, "Salary", null, [])
        ];
        PlanDto plan = new(2026,
        [
            new(home, "Home", null, false, []),
            new(water, "Water", home, false, [new PlanLineDto(Guid.NewGuid(), "Municipal water", LineDirection.Expense, new decimal[12], 0)]),
            new(salary, "Salary", null, false, [])
        ]);

        BudgetCategoryRow[] folded = [.. BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, categories, plan: plan).Rows];
        BudgetCategoryRow[] opened = [.. BudgetPageModel.Create(new BudgetQuery(2026, Open: home.ToString()), exists: true, July2026, categories, plan: plan).Rows];
        BudgetCategoryRow[] formOpen = [.. BudgetPageModel.Create(new BudgetQuery(2026, Edit: water), exists: true, July2026, categories, plan: plan).Rows];

        ItShouldFoldEveryCategoryByDefault();
        ItShouldShowASubcategoryOnlyWhileItsParentIsOpen();
        ItShouldOpenTheCategoriesAboveAnOpenForm();
        ItShouldKeepTheOpenCategoriesInTheAddress();

        void ItShouldFoldEveryCategoryByDefault() => folded.ShouldSatisfyAllConditions(
            r => r.Select(row => row.Open).ShouldBe([false, false, false]),
            r => r.Select(row => row.Shown).ShouldBe([true, false, true]));

        void ItShouldShowASubcategoryOnlyWhileItsParentIsOpen() => opened.ShouldSatisfyAllConditions(
            r => r.Select(row => row.Open).ShouldBe([true, false, false]),
            r => r.Select(row => row.Shown).ShouldBe([true, true, true]),
            r => r[1].ShowsContent.ShouldBeFalse());

        void ItShouldOpenTheCategoriesAboveAnOpenForm() => formOpen.ShouldSatisfyAllConditions(
            r => r.Select(row => row.Open).ShouldBe([true, true, false]),
            r => r[1].ShowsContent.ShouldBeTrue());

        void ItShouldKeepTheOpenCategoriesInTheAddress()
        {
            folded[0].ToggleUrl.ShouldBe($"/budgets?year=2026&open={home}");
            opened[0].ToggleUrl.ShouldBe("/budgets?year=2026");
            new BudgetQuery(2026, Open: home.ToString()).ToggleOpen(salary).ShouldBe($"/budgets?year=2026&open={home},{salary}");
            BudgetQuery.From("2026", null, null, 2026, open: $"{salary},nonsense,{salary}").Open.ShouldBe(salary.ToString());
        }
    }
}

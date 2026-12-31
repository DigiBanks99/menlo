using Menlo.Api.Budget;
using Menlo.Api.Ui.Receipts;
using Menlo.Api.Ui.Shared;
using Menlo.Api.Ui.Statements;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// What the budget page shows: which year, which side rail section is open, which category's form is open under
/// its row, and which month's table is open in place of the grid. All four are in the URL.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Panel">The key of the open side rail section, or null when the rail is closed.</param>
/// <param name="Edit">The category whose form is open, or null when none is.</param>
/// <param name="Month">The month, from 1 to 12, whose table is open, or null when the grid is shown.</param>
/// <param name="View">"household", a member's ID, or "rental:" and a rental unit's ID for that view of the year, or null for the whole plan.</param>
/// <param name="Who">The "Who it is for" filter: "household", "member:{id}" or "tag:{id}", or null for every line.</param>
/// <param name="TaxYear">Whether a rental unit's view shows its tax-year report, March of the year to the next February, in place of the grid.</param>
/// <param name="Open">The categories opened in the grid, as their IDs joined by commas; every category is folded by default.</param>
/// <param name="Fold">The sections folded to their totals: "income", "expenses" or "all"; every section is open by default.</param>
public sealed record BudgetQuery(int Year, string? Panel = null, Guid? Edit = null, int? Month = null, string? View = null, string? Who = null, bool TaxYear = false, string? Open = null, string? Fold = null, string? Pay = null)
{
    /// <summary>The page's address.</summary>
    public const string Path = "/budgets";

    /// <summary>
    /// Reads the query string. A missing or impossible year falls back to the current year; an unknown section closes
    /// the rail, and anything but a category ID closes the form.
    /// </summary>
    public static BudgetQuery From(HttpRequest request, int currentYear) =>
        From(request.Query["year"], request.Query["panel"], request.Query["edit"], currentYear, request.Query["month"], request.Query["view"], request.Query["who"], request.Query["taxyear"], request.Query["open"], request.Query["fold"], request.Query["pay"]);

    /// <summary>
    /// Reads the page's state from the values a request sent for it. A month that isn't 1 to 12 shows the grid, and a
    /// view that is neither "household", a member's ID nor a rental unit's shows the whole plan. A filter that names no one shows every line.
    /// </summary>
    public static BudgetQuery From(string? year, string? panel, string? edit, int currentYear, string? month = null, string? view = null, string? who = null, string? taxYear = null, string? open = null, string? fold = null, string? pay = null)
    {
        int parsedYear = int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
                   && parsed is >= BudgetAggregate.MinYear and <= BudgetAggregate.MaxYear
            ? parsed
            : currentYear;

        string? parsedView = ViewOf(view);

        return new BudgetQuery(
            parsedYear,
            BudgetRailSection.IsKnown(panel) ? panel : null,
            Guid.TryParse(edit, out Guid category) ? category : null,
            int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out int openMonth) && openMonth is >= 1 and <= 12
                ? openMonth
                : null,
            parsedView,
            BudgetWhoFilter.Normalise(who),
            taxYear == "1" && parsedView?.StartsWith(BudgetViewPickerModel.RentalPrefix, StringComparison.Ordinal) == true,
            OpenOf(open),
            FoldOf(fold),
            BudgetPaymentsTarget.Parse(pay)?.Value);
    }

    /// <summary>The value of <c>open</c> that opens every category.</summary>
    public const string AllOpen = "all";

    // Only category IDs are kept, each once and in the order given, so one set of open categories has one spelling
    private static string? OpenOf(string? open)
    {
        if (open == AllOpen)
        {
            return AllOpen;
        }

        string[] ids =
        [
            .. (open ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(id => Guid.TryParse(id, out Guid parsed) ? parsed.ToString() : null)
                .OfType<string>()
                .Distinct()
        ];
        return ids.Length == 0 ? null : string.Join(',', ids);
    }

    /// <summary>The value of <c>fold</c> that folds every section.</summary>
    public const string AllFolded = "all";

    private static readonly string[] FoldKeys = ["income", "expenses"];

    // Only the section names are kept, each once and in a fixed order; both folded is spelled "all"
    private static string? FoldOf(string? fold)
    {
        string[] named = fold == AllFolded
            ? FoldKeys
            : (fold ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] keys = [.. FoldKeys.Where(named.Contains)];

        return keys.Length switch
        {
            0 => null,
            _ when keys.Length == FoldKeys.Length => AllFolded,
            _ => keys[0]
        };
    }

    /// <summary>Whether the query folds a section ("income" or "expenses") to its total.</summary>
    public bool IsFolded(string sectionKey) =>
        Fold == AllFolded || (Fold is not null && Fold.Split(',').Contains(sectionKey));

    /// <summary>The address with a section folded to its total, or opened again when it is folded.</summary>
    public string ToggleFold(string sectionKey)
    {
        string[] next = [.. FoldKeys.Where(key => key == sectionKey ? !IsFolded(key) : IsFolded(key))];
        return (this with { Fold = FoldOf(string.Join(',', next)) }).Url();
    }

    /// <summary>Whether the query opens a category in the grid.</summary>
    public bool IsOpen(Guid categoryId) =>
        Open == AllOpen || (Open is not null && Open.Split(',').Contains(categoryId.ToString()));

    /// <summary>The address with a category opened in the grid, or folded again when it is open.</summary>
    public string ToggleOpen(Guid categoryId)
    {
        string[] open = (Open == AllOpen ? string.Empty : Open ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries);
        string id = categoryId.ToString();
        string[] next = [.. open.Contains(id) ? open.Where(other => other != id) : open.Append(id)];
        return (this with { Open = next.Length == 0 ? null : string.Join(',', next) }).Url();
    }

    // The household's, a member's or a rental unit's: each ID is kept as the ID alone, so one address has one spelling
    private static string? ViewOf(string? view) => view switch
    {
        BudgetViewPickerModel.Household => view,
        _ when Guid.TryParse(view, out Guid member) => member.ToString(),
        _ when view is not null
            && view.StartsWith(BudgetViewPickerModel.RentalPrefix, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(view.AsSpan(BudgetViewPickerModel.RentalPrefix.Length), out Guid unit) => BudgetViewPickerModel.RentalValue(unit),
        _ => null
    };

    /// <summary>The rental unit whose view the query names, or none.</summary>
    public Guid? RentalUnitView =>
        View is not null && View.StartsWith(BudgetViewPickerModel.RentalPrefix, StringComparison.Ordinal)
            ? Guid.Parse(View.AsSpan(BudgetViewPickerModel.RentalPrefix.Length))
            : null;

    /// <summary>The address of this state.</summary>
    public string Url()
    {
        string url = $"{Path}?year={Year.ToString(CultureInfo.InvariantCulture)}";
        if (Month is { } month)
        {
            url += $"&month={month.ToString(CultureInfo.InvariantCulture)}";
        }

        if (Panel is not null)
        {
            url += $"&panel={Uri.EscapeDataString(Panel)}";
        }

        if (View is not null)
        {
            url += $"&view={View}";
        }

        if (Who is not null)
        {
            url += $"&who={Uri.EscapeDataString(Who)}";
        }

        // The tax-year report belongs to a rental unit's view, so no other view keeps it
        if (TaxYear && RentalUnitView is not null)
        {
            url += "&taxyear=1";
        }

        if (Open is not null)
        {
            url += $"&open={Open}";
        }

        if (Fold is not null)
        {
            url += $"&fold={Fold}";
        }

        if (Pay is not null)
        {
            url += $"&pay={Pay}";
        }

        return Edit is { } edit ? $"{url}&edit={edit}" : url;
    }

    /// <summary>The address with a section opened, or closed when it is the one already open.</summary>
    public string Toggle(string panel) => (this with { Panel = Panel == panel ? null : panel }).Url();

    /// <summary>The address with the rental unit's tax-year report shown, or the grid again when it already is.</summary>
    public string ToggleTaxYear() => (this with { TaxYear = !TaxYear }).Url();

    /// <summary>The address with a month's table open, or the grid again when it is the one already open.</summary>
    public string ToggleMonth(int month) => (this with { Month = Month == month ? null : month }).Url();

    /// <summary>The payments the query opens under a line or a category, or none.</summary>
    public BudgetPaymentsTarget? PayTarget => BudgetPaymentsTarget.Parse(Pay);

    /// <summary>The address with a line's month of payments open under it, or closed when it is the one already open.</summary>
    public string TogglePay(Guid lineId, int month) => TogglePay(new BudgetPaymentsTarget(lineId, month));

    /// <summary>The address with a category's month of payments open under it, or closed when it is the one already open.</summary>
    public string ToggleCategoryPay(Guid categoryId, int month) => TogglePay(new BudgetPaymentsTarget(categoryId, month, IsCategory: true));

    private string TogglePay(BudgetPaymentsTarget target) => (this with { Pay = Pay == target.Value ? null : target.Value }).Url();

    /// <summary>The address with a category's form open, or closed when it is the one already open.</summary>
    public string ToggleEdit(Guid categoryId) => (this with { Edit = Edit == categoryId ? null : categoryId }).Url();
}

/// <summary>
/// The budget page's view model.
/// </summary>
/// <param name="Year">The year shown.</param>
/// <param name="Title">The page heading, such as "2026 budget".</param>
/// <param name="Exists">Whether the year has a budget. When it hasn't, the page offers to create it.</param>
/// <param name="YearNav">The title's previous and next year links, and the way back to the current year.</param>
/// <param name="Months">The month strip: twelve months.</param>
/// <param name="YearTile">The month strip's last tile, for the whole year.</param>
/// <param name="Rail">The side rail's sections.</param>
/// <param name="OpenSection">The open section, or null.</param>
/// <param name="CloseUrl">The address that closes the open section.</param>
/// <param name="Offer">The offer to create the year's budget.</param>
/// <param name="Url">The address of this state, which the frame reloads when the categories change.</param>
/// <param name="Rows">The grid's category rows: each top-level category, then its subcategories.</param>
/// <param name="AddCategory">The inline form that adds a category.</param>
/// <param name="Working">The banner over the grid while the member works on a proposal; null while they work on the plan.</param>
/// <param name="Preview">The banner over the grid while proposals are switched on; null while none is.</param>
/// <param name="MonthTable">The open month's table, shown in place of the grid; null while the grid shows.</param>
/// <param name="Views">The header's view picker; null while the year has no budget.</param>
/// <param name="Filter">The note above the grid while the "Who it is for" filter is set; null otherwise.</param>
/// <param name="TaxYear">The "Tax year" switch and, while it is on, the report in the grid's place; null outside a rental unit's view.</param>
/// <param name="Sections">The grid's two sections, income then expenses, each with its category rows and its total.</param>
/// <param name="NetTiles">What the grid's Net row shows: the twelve months, then the year. The strip's tiles, unless the
/// "Who it is for" filter is set, when the net of the lines it lets through.</param>
public sealed record BudgetPageModel(
    int Year,
    string Title,
    bool Exists,
    BudgetYearNavModel YearNav,
    IReadOnlyList<BudgetMonthTile> Months,
    BudgetMonthTile YearTile,
    IReadOnlyList<BudgetRailItem> Rail,
    BudgetRailItem? OpenSection,
    string CloseUrl,
    BudgetCreateOffer Offer,
    string Url,
    IReadOnlyList<BudgetCategoryRow> Rows,
    BudgetCategoryFormModel AddCategory,
    BudgetWorkBannerModel? Working = null,
    BudgetPreviewBannerModel? Preview = null,
    BudgetMonthTableModel? MonthTable = null,
    BudgetViewPickerModel? Views = null,
    BudgetWhoNoticeModel? Filter = null,
    BudgetTaxYearModel? TaxYear = null,
    IReadOnlyList<BudgetGridSection>? Sections = null,
    IReadOnlyList<BudgetMonthTile>? NetTiles = null,
    BudgetQuery? Query = null,
    BudgetPaymentsModel? Payments = null)
{
    /// <summary>The address that opens a line's month of payments under it, or closes it; none for a page that has no query.</summary>
    public string? PayUrl(Guid lineId, int month) => Query?.TogglePay(lineId, month);

    /// <summary>Whether a line's month of payments is open under it.</summary>
    public bool IsPayOpen(Guid lineId, int month) => Payments is { IsCategory: false } open && open.Id == lineId && open.Month == month;

    /// <summary>The address that opens a category's month of payments under it, or closes it; none for a page that has no query.</summary>
    public string? CategoryPayUrl(Guid categoryId, int month) => Query?.ToggleCategoryPay(categoryId, month);

    /// <summary>Whether a category's month of payments is open under it.</summary>
    public bool IsCategoryPayOpen(Guid categoryId, int month) => Payments is { IsCategory: true } open && open.Id == categoryId && open.Month == month;

    /// <summary>The grid's sections; none while the year has no budget.</summary>
    public IReadOnlyList<BudgetGridSection> GridSections => Sections ?? [];

    /// <summary>The grid's Net row: a tile for each month, then the year.</summary>
    public IReadOnlyList<BudgetMonthTile> NetRow => NetTiles ?? [.. Months, YearTile];

    /// <summary>
    /// What the grid's Net row shows for actuals: the thirteen columns (twelve months, then the year), each null where
    /// nothing is recorded; null when nothing is. Income recorded less expenses recorded.
    /// </summary>
    public IReadOnlyList<string?>? NetActuals
    {
        get
        {
            BudgetRollup income = GridSections.FirstOrDefault(section => section.Key == BudgetGridSection.IncomeKey)?.Total ?? BudgetRollup.Empty;
            BudgetRollup expenses = GridSections.FirstOrDefault(section => section.Key == BudgetGridSection.ExpenseKey)?.Total ?? BudgetRollup.Empty;
            decimal?[] months =
            [
                .. Enumerable.Range(0, 12).Select(index => income.Actual[index] is null && expenses.Actual[index] is null
                    ? (decimal?)null
                    : (income.Actual[index] ?? 0m) - (expenses.Actual[index] ?? 0m))
            ];

            return months.All(net => net is null)
                ? null
                : [.. months.Select(net => net is { } value ? MoneyFormat.Rand(value) : null), MoneyFormat.Rand(months.Sum(net => net ?? 0m))];
        }
    }

    /// <summary>The grid's number of columns: the names, the twelve months and the year.</summary>
    public int ColumnCount => Months.Count + 2;

    /// <summary>What the eyebrow above the title says: the view being shown, such as "Whole plan view", or the household budget when there are no views.</summary>
    public string Eyebrow => Views is { } views ? $"{views.Current.Name} view" : "Household budget";

    /// <summary>Whether the grid has an actual to explain, so the legend shows above it.</summary>
    public bool ShowActualsLegend => GridSections.SelectMany(section => section.Rows).Any(row =>
        row.Lines.Any(line => line.Actuals is { } actuals && actuals.Any(actual => actual is not null))
        || row.PayslipRows.Any(payslip => payslip.NetActual.Any(actual => actual is not null)));

    /// <summary>"open" while a side rail section is open, otherwise "closed". The CSS lays the frame out by it.</summary>
    public string RailState => OpenSection is null ? "closed" : "open";

    /// <summary>The address of the year's home loan.</summary>
    public string HomeLoanUrl => BudgetLinks.HomeLoan(Year);

    /// <summary>
    /// Builds the page for a year.
    /// </summary>
    /// <param name="query">The year and open section.</param>
    /// <param name="exists">Whether the year has a budget.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="categories">The budget's top-level categories, each with its subcategories; empty when the year has no budget.</param>
    /// <param name="receipts">The receipts waiting to be checked, for the Payments section; none when it isn't loaded.</param>
    /// <param name="receiptCount">How many receipts and statements are waiting, for the Payments icon.</param>
    /// <param name="plan">The year's plan: each category's lines and what they plan each month, previewed with the
    /// proposal being worked on; none when the year has no budget.</param>
    /// <param name="triggers">The year's triggers, for the Triggers section; none when it isn't loaded or the year has no budget.</param>
    /// <param name="proposals">The year's proposals, for the Proposals section; none when it isn't loaded or the year has no budget.</param>
    /// <param name="agent">How the agent stands, for the Proposals section; none when it isn't loaded.</param>
    /// <param name="working">The proposal the member is working on; none while they work on the plan.</param>
    /// <param name="switchedOn">The proposals the member has switched on, first switched on first.</param>
    /// <param name="formPlan">The plan the category forms are filled from; the plan itself when none is given.</param>
    /// <param name="month">The table of the month the query opens; none while the grid shows.</param>
    /// <param name="household">The household view, which fills the view picker; none when the year has no budget.</param>
    /// <param name="rentalViews">The rental units' views, which fill the view picker after the members.</param>
    /// <param name="view">The view the query chose, whose nets and lines the page shows in place of the plan's; none
    /// while the page shows the whole plan.</param>
    /// <param name="who">What the "Who it is for" filter offers: the members who have signed in and the beneficiary tags.</param>
    /// <param name="beneficiaries">Who each line is for, by line ID, which the filter reads; none while it isn't loaded.</param>
    /// <param name="rentalUnits">The household's rental units, for the Year tools and Proposals sections; none while it isn't loaded.</param>
    /// <param name="taxYear">The rental unit's tax-year report, read while the query asks for it.</param>
    /// <param name="payments">The month of payments the query opens under a line, or none.</param>
    /// <param name="foldedTriggers">The triggers year copy folded into the year, for the Triggers section; none when not loaded.</param>
    /// <param name="members">The members who have signed in, for the Proposals and Year tools sections; none while they aren't loaded.</param>
    /// <param name="me">The member using the page, who a new payslip starts out for.</param>
    /// <param name="statements">The statements with rows to decide, for the Payments section; none when it isn't loaded.</param>
    public static BudgetPageModel Create(
        BudgetQuery query,
        bool exists,
        DateOnly currentMonth,
        IReadOnlyList<CategoryDto>? categories = null,
        ReceiptListModel? receipts = null,
        ReceiptCountModel? receiptCount = null,
        PlanDto? plan = null,
        IReadOnlyList<TriggerDto>? triggers = null,
        IReadOnlyList<ProposalDto>? proposals = null,
        AgentStatusDto? agent = null,
        ProposalDto? working = null,
        IReadOnlyCollection<Guid>? switchedOn = null,
        PlanDto? formPlan = null,
        MonthTableDto? month = null,
        BudgetViewDto? household = null,
        BudgetViewDto? view = null,
        IReadOnlyList<RentalViewDto>? rentalViews = null,
        BudgetWhoChoices? who = null,
        IReadOnlyDictionary<Guid, BeneficiaryDto>? beneficiaries = null,
        IReadOnlyList<RentalUnitDto>? rentalUnits = null,
        RentalTaxYearDto? taxYear = null,
        IReadOnlyList<FoldedTriggerDto>? foldedTriggers = null,
        BudgetPaymentsModel? payments = null,
        IReadOnlyList<MemberDto>? members = null,
        Guid? me = null,
        IReadOnlyList<StatementListItemModel>? statements = null)
    {
        categories ??= [];
        switchedOn ??= [];
        string year = query.Year.ToString(CultureInfo.InvariantCulture);

        BudgetYearNavModel yearNav = BudgetYearNavModel.For(query, currentMonth.Year);

        // The whole plan's net leaves out a payslip's gross, its deductions and its tax: only net pay and other income count
        IReadOnlyList<ViewPayslipDto> payslips = (view ?? household)?.Payslips ?? [];
        HashSet<Guid> notCounted = view is null
            ? [.. payslips.SelectMany(payslip => payslip.Lines.Where(line => !line.IsNetPay).Select(line => line.Line.LineId))]
            : [];

        BudgetMonthTile[] months =
        [
            .. Enumerable.Range(1, 12).Select(number => BudgetMonthTile.For(query.Year, number, currentMonth, plan, notCounted) with
            {
                Url = query.ToggleMonth(number),
                IsOpen = query.Month == number
            })
        ];

        BudgetMonthTile yearTile = BudgetMonthTile.ForYear(query.Year, plan, notCounted);
        if (view is not null)
        {
            IReadOnlyList<decimal>? storedNet = view.Totals.StoredNetPlanned;
            months = [.. months.Select((tile, index) => BudgetViewGrid.WithNet(tile, view.Totals.NetPlanned[index], storedNet?[index]))];
            yearTile = BudgetViewGrid.WithNet(yearTile, view.Totals.NetPlanned.Sum(), storedNet?.Sum());
        }

        BudgetMonthTile planYearTile = BudgetMonthTile.ForYear(query.Year, plan, notCounted);
        IReadOnlyList<BudgetCategoryRow> rows = BudgetCategoryRow.From(query, categories, plan, currentMonth, formPlan);
        BudgetWhoModel whoModel = BudgetWhoModel.For(query, who ?? BudgetWhoChoices.None);

        BudgetRailItem[] rail =
        [
            .. BudgetRailSection.All.Select(section => new BudgetRailItem(
                section,
                query.Toggle(section.Key),
                section.Key == query.Panel,
                section.Key == BudgetRailSection.PaymentsKey
                    ? ReceiptRailModel.For(query.Year, query.Url(), receipts ?? new ReceiptListModel([]), statements ?? [])
                    : null,
                section.Key == BudgetRailSection.PaymentsKey ? receiptCount ?? new ReceiptCountModel(0) : null,
                section.Key == BudgetRailSection.ChecklistKey ? BudgetChecklistModel.For(query, plan) : null,
                section.Key == BudgetRailSection.TriggersKey && triggers is not null
                    ? BudgetTriggersModel.For(query.Year, triggers, currentMonth, section.Empty, foldedTriggers, plan?.Triggers, working?.Id)
                    : null,
                section.Key == BudgetRailSection.ProposalsKey && proposals is not null
                    ? BudgetProposalsModel.For(query.Year, proposals, section.Empty, working?.Id, switchedOn, plan?.Proposals, plan, agent, rentalUnits, members)
                    : null,
                section.Key == BudgetRailSection.YearKey
                    ? BudgetYearToolsModel.For(
                        query.Year,
                        rentalUnits ?? [],
                        BudgetPayslipToolsModel.For(query.Year, currentMonth, household?.Payslips ?? [], members ?? [], categories, me))
                    : null,
                section.Key == BudgetRailSection.WhoKey ? whoModel : null))
        ];

        IReadOnlyList<BudgetCategoryRow> planRows = BudgetPayslipGridRow.Attach(rows, view is null ? payslips : [], query, currentMonth);
        IReadOnlyList<BudgetCategoryRow> gridRows = view is null ? planRows : BudgetPayslipGridRow.Attach(BudgetViewGrid.Apply(rows, view, currentMonth), payslips, query, currentMonth);
        IReadOnlyList<BudgetCategoryRow> shown = BudgetWhoFilter.Apply(gridRows, query.Who, beneficiaries);
        BudgetViewPickerModel? picker = household is null ? null : BudgetViewPickerModel.For(query, household, rentalViews, planYearTile.Net, planYearTile.WasNet);
        IReadOnlyList<BudgetGridSection> sections = BudgetGridSections.Build(shown, query);
        IReadOnlyList<BudgetMonthTile> netRow = NetRowOf(query, [.. months, yearTile], sections);

        return new BudgetPageModel(
            query.Year,
            $"{year} budget",
            exists,
            yearNav,
            months,
            yearTile,
            rail,
            rail.FirstOrDefault(item => item.IsOpen),
            (query with { Panel = null }).Url(),
            new BudgetCreateOffer(
                BudgetQuery.Path,
                year,
                $"No budget for {year} yet",
                $"A budget plans what the household expects to earn and spend in {year}, month by month.",
                $"Create the {year} budget"),
            query.Url(),
            shown,
            BudgetCategoryFormModel.Blank(query.Year, categories),
            working is null ? null : BudgetWorkBannerModel.For(query.Year, working),
            BudgetPreviewBannerModel.For(query.Year, plan?.Proposals, switchedOn),
            month is null ? null : BudgetMonthTableModel.For(month, (query with { Month = null }).Url(), gridRows, query, view is null ? null : picker?.Current.Name),
            picker,
            query.Who is null ? null : whoModel.Notice,
            view is not null && query.RentalUnitView is not null ? BudgetTaxYearModel.For(query, taxYear) : null,
            sections,
            netRow,
            query,
            payments);
    }

    // The strip's tiles, unless the "Who it is for" filter is set: then the net of the lines it lets through, so the
    // Net row is always the income total less the expenses total of the grid it closes
    private static IReadOnlyList<BudgetMonthTile> NetRowOf(BudgetQuery query, IReadOnlyList<BudgetMonthTile> tiles, IReadOnlyList<BudgetGridSection> sections)
    {
        if (query.Who is null)
        {
            return tiles;
        }

        decimal[] net =
        [
            .. Enumerable.Range(0, 12).Select(index =>
                sections.Where(section => section.Key == BudgetGridSection.IncomeKey).Sum(section => section.Total.Planned[index])
                - sections.Where(section => section.Key == BudgetGridSection.ExpenseKey).Sum(section => section.Total.Planned[index]))
        ];

        return
        [
            .. tiles.Select((tile, index) => tile.Net is null
                ? tile
                : tile with { Net = MoneyFormat.Rand(index < 12 ? net[index] : net.Sum()), WasNet = null })
        ];
    }
}

/// <summary>
/// The budget page title's year navigation: "‹ 2027 budget ›", and a way back to the current year.
/// </summary>
/// <param name="PreviousUrl">The address of the previous year's budget page; null before the first year a budget can have.</param>
/// <param name="NextUrl">The address of the next year's budget page; null after the last year a budget can have.</param>
/// <param name="ThisYearUrl">The address of the current year's page; null while the page shows the current year.</param>
public sealed record BudgetYearNavModel(string? PreviousUrl, string? NextUrl, string? ThisYearUrl)
{
    /// <summary>
    /// The navigation for a year. A year without a budget is as reachable as one with: its page offers to create it.
    /// Each link keeps the view and the "Who it is for" filter, and drops what belongs to one year's page.
    /// </summary>
    /// <param name="query">The page's state.</param>
    /// <param name="currentYear">The current year.</param>
    public static BudgetYearNavModel For(BudgetQuery query, int currentYear)
    {
        string? To(int year) =>
            year is >= BudgetAggregate.MinYear and <= BudgetAggregate.MaxYear
                ? new BudgetQuery(year, View: query.View, Who: query.Who).Url()
                : null;

        return new BudgetYearNavModel(To(query.Year - 1), To(query.Year + 1), query.Year == currentYear ? null : To(currentYear));
    }
}

/// <summary>
/// A tile of the month strip.
/// </summary>
/// <param name="Name">The short name shown, such as "Jan".</param>
/// <param name="FullName">The full name, such as "January 2026".</param>
/// <param name="State">"frozen", "current" or "ahead", or "year" for the year tile. The CSS styles each.</param>
/// <param name="StateLabel">What the state means, for a frozen or the current month; null otherwise.</param>
/// <param name="Net">What the month's income less its expenses plans, or null while the plan has no lines.</param>
/// <param name="WasNet">In a preview, the net the stored plan has, when the preview changes it; otherwise null.</param>
/// <param name="Url">The address that opens the month's table, or closes it when it is open; null for the year tile.</param>
/// <param name="IsOpen">Whether the month's table is open.</param>
public sealed record BudgetMonthTile(
    string Name,
    string FullName,
    string State,
    string? StateLabel,
    string? Net = null,
    string? WasNet = null,
    string? Url = null,
    bool IsOpen = false)
{
    /// <summary>The value of the tile's data-sign: "negative" below zero, otherwise "positive".</summary>
    public string Sign => Net is not null && Net.StartsWith('\u2212') ? "negative" : "positive";

    /// <summary>The year's tile: the nets of the twelve months added.</summary>
    public static BudgetMonthTile ForYear(int year, PlanDto? plan, IReadOnlySet<Guid>? notCounted = null)
    {
        (decimal? net, decimal? was) = NetOf(plan, Enumerable.Range(0, 12), notCounted);

        return new BudgetMonthTile("Year", $"All of {year}", "year", null, Format(net), WasOf(net, was));
    }

    private static string? Format(decimal? net) => net is { } value ? MoneyFormat.Rand(value) : null;

    private static string? WasOf(decimal? net, decimal? was) => was is { } value && value != net ? MoneyFormat.Rand(value) : null;

    // Income less expenses over the months, and the same from the stored plan; none while the plan has no lines
    private static (decimal? Net, decimal? Was) NetOf(PlanDto? plan, IEnumerable<int> indexes, IReadOnlySet<Guid>? notCounted)
    {
        PlanLineDto[] lines = [.. plan?.Categories.SelectMany(category => category.Lines).Where(line => notCounted is null || !notCounted.Contains(line.Id)) ?? []];
        if (lines.Length == 0)
        {
            return (null, null);
        }

        int[] months = [.. indexes];
        decimal Sum(Func<PlanLineDto, IReadOnlyList<decimal>> amounts) => lines.Sum(line =>
            (line.Direction == LineDirection.Income ? 1 : -1) * months.Sum(index => amounts(line)[index]));

        return (Sum(line => line.Months), Sum(line => line.StoredMonths ?? line.Months));
    }

    /// <summary>The value of aria-expanded and data-open: "true" while the month's table is open.</summary>
    public string Expanded => IsOpen ? "true" : "false";

    /// <summary>The grid column's class: "budget-grid__col" and its state, for the backdrop and the current month's borders.</summary>
    public string ColumnClass => State switch
    {
        "frozen" => "budget-grid__col budget-grid__col--frozen",
        "current" => "budget-grid__col budget-grid__col--now",
        "year" => "budget-grid__col budget-grid__col--year",
        _ => "budget-grid__col"
    };

    /// <summary>The small label under the month's name in the grid: "Frozen" or "Now"; null for any other column.</summary>
    public string? GridLabel => State switch
    {
        "frozen" => "Frozen",
        "current" => "Now",
        _ => null
    };

    /// <summary>Whether this is the current month.</summary>
    public bool IsCurrent => State == "current";

    /// <summary>The value of aria-current: "date" for the current month.</summary>
    public string? AriaCurrent => IsCurrent ? "date" : null;

    /// <summary>The tile for a month of a year.</summary>
    public static BudgetMonthTile For(int year, int month, DateOnly currentMonth, PlanDto? plan = null, IReadOnlySet<Guid>? notCounted = null)
    {
        DateOnly first = new(year, month, 1);
        BudgetMonthState state = BudgetCalendar.StateOf(year, month, currentMonth);
        (decimal? net, decimal? was) = NetOf(plan, [month - 1], notCounted);

        return new BudgetMonthTile(
            first.ToString("MMM", CultureInfo.InvariantCulture),
            first.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
            state switch
            {
                BudgetMonthState.Frozen => "frozen",
                BudgetMonthState.Current => "current",
                _ => "ahead"
            },
            state switch
            {
                BudgetMonthState.Frozen => "Frozen",
                BudgetMonthState.Current => "This month",
                _ => null
            },
            Format(net),
            WasOf(net, was));
    }
}

/// <summary>
/// A section of the side rail.
/// </summary>
/// <param name="Key">Its key in the URL.</param>
/// <param name="Label">Its name.</param>
/// <param name="Icon">Its icon in the rail.</param>
/// <param name="Empty">What it says while it has nothing to show.</param>
public sealed record BudgetRailSection(string Key, string Label, MnlIconName Icon, string Empty)
{
    /// <summary>The key of the Payments section: taking a photo of a slip, and the receipts waiting to be checked.</summary>
    public const string PaymentsKey = "payments";

    /// <summary>The key of the Set-up checklist section: how many categories are set up, and the ones that aren't.</summary>
    public const string ChecklistKey = "checklist";

    /// <summary>The key of the Proposals section: named sets of changes that try out the plan without touching it.</summary>
    public const string ProposalsKey = "proposals";

    /// <summary>The key of the Triggers section: what is expected to happen, and when.</summary>
    public const string TriggersKey = "triggers";

    /// <summary>The key of the Year tools section: copying the year to the next one.</summary>
    public const string YearKey = "year";

    /// <summary>The key of the "Who it is for" section: which lines the grid shows, by who they are for.</summary>
    public const string WhoKey = "who";

    /// <summary>The key of the "How to read the grid" section.</summary>
    public const string KeyKey = "key";

    /// <summary>The sections, in the order the rail shows them.</summary>
    public static IReadOnlyList<BudgetRailSection> All { get; } =
    [
        new(PaymentsKey, "Payments", MnlIconName.Receipt, "Nothing to show yet."),
        new(ChecklistKey, "Set-up checklist", MnlIconName.ListChecks, "Nothing to check yet."),
        new(ProposalsKey, "Proposals", MnlIconName.Lightbulb, "No proposals yet. A proposal tries out changes without touching the plan."),
        new(TriggersKey, "Triggers", MnlIconName.Zap, "No triggers yet. A trigger is an expected event whose date may move."),
        new(YearKey, "Year tools", MnlIconName.Calendar, "Nothing to show yet."),
        new(WhoKey, "Who it is for", MnlIconName.Users, "Nothing to filter yet."),
        new(KeyKey, "How to read the grid", MnlIconName.Info, "Months before this month are frozen and shaded: their plan can no longer change. This month is marked.")
    ];

    /// <summary>Whether a key names a section.</summary>
    public static bool IsKnown(string? key) => All.Any(section => section.Key == key);
}

/// <summary>
/// A side rail section as the page shows it.
/// </summary>
/// <param name="Section">The section.</param>
/// <param name="ToggleUrl">The address that opens it, or closes it when it is open.</param>
/// <param name="IsOpen">Whether it is open.</param>
/// <param name="Receipts">What the Payments section shows when it is open; null for the other sections.</param>
/// <param name="ReceiptCount">The count on the Payments icon; null for the other sections.</param>
/// <param name="Checklist">What the Set-up checklist section shows; null for the other sections.</param>
/// <param name="Triggers">What the Triggers section shows; null for the other sections, and while the triggers aren't loaded.</param>
/// <param name="Proposals">What the Proposals section shows; null for the other sections, and while the proposals aren't loaded.</param>
/// <param name="YearTools">What the Year tools section shows; null for the other sections.</param>
/// <param name="Who">What the "Who it is for" section shows; null for the other sections.</param>
public sealed record BudgetRailItem(
    BudgetRailSection Section,
    string ToggleUrl,
    bool IsOpen,
    ReceiptRailModel? Receipts = null,
    ReceiptCountModel? ReceiptCount = null,
    BudgetChecklistModel? Checklist = null,
    BudgetTriggersModel? Triggers = null,
    BudgetProposalsModel? Proposals = null,
    BudgetYearToolsModel? YearTools = null,
    BudgetWhoModel? Who = null)
{
    /// <summary>The value of the icon link's aria-expanded.</summary>
    public string Expanded => IsOpen ? "true" : "false";

    /// <summary>The value of aria-controls: the panel, while this section is the one open in it.</summary>
    public string? Controls => IsOpen ? BudgetRail.PanelId : null;
}

/// <summary>
/// The side rail's set-up checklist: how many of the categories that hold lines are set up, and the ones that aren't,
/// in the grid's order. A category is set up once its form has been saved, and stays set up. A category with
/// subcategories holds no lines, so it isn't counted; an empty category that can hold lines is, because adding its
/// first line and saving its form is how it gets set up.
/// </summary>
/// <param name="Summary">How many are set up, such as "1 of 4 set up".</param>
/// <param name="Percent">How much is set up, 0 to 100, for the progress bar.</param>
/// <param name="Items">The categories not yet set up, each opening its form.</param>
/// <param name="Message">What the list says when it is empty: every category is set up, or there are none yet; null
/// while some are left.</param>
public sealed record BudgetChecklistModel(string Summary, decimal Percent, IReadOnlyList<BudgetChecklistItem> Items, string? Message)
{
    /// <summary>The checklist for a year's plan, as the page with that state shows it.</summary>
    /// <param name="query">The page's state: each item keeps it, and opens its category's form.</param>
    /// <param name="plan">The year's plan, or none when the year has no budget.</param>
    public static BudgetChecklistModel For(BudgetQuery query, PlanDto? plan)
    {
        IReadOnlyList<PlanCategoryDto> categories = plan?.Categories ?? [];
        PlanCategoryDto[] holding = [.. categories.Where(category => categories.All(other => other.ParentId != category.Id))];
        int setUp = holding.Count(category => category.IsSetUp);

        BudgetChecklistItem[] items =
        [
            .. holding
                .Where(category => !category.IsSetUp)
                .Select(category =>
                {
                    string url = (query with { Edit = category.Id }).Url();
                    return new BudgetChecklistItem(category.Id, category.Name, url, query.Edit == category.Id);
                })
        ];

        string? message = (holding.Length, items.Length) switch
        {
            (0, _) => "No categories yet. Add one in Year tools, then plan its lines.",
            (_, 0) => "Every category is set up.",
            _ => null
        };

        return new BudgetChecklistModel(
            $"{setUp.ToString(CultureInfo.InvariantCulture)} of {holding.Length.ToString(CultureInfo.InvariantCulture)} set up",
            holding.Length == 0 ? 0m : Math.Round(100m * setUp / holding.Length, 2),
            items,
            message);
    }
}

/// <summary>
/// A category on the set-up checklist.
/// </summary>
/// <param name="Id">The category's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Url">The address of the page with its form open.</param>
/// <param name="IsOpen">Whether its form is the one open.</param>
public sealed record BudgetChecklistItem(Guid Id, string Name, string Url, bool IsOpen)
{
    /// <summary>The link's accessible name.</summary>
    public string Label => $"Set up {Name}";
}

/// <summary>
/// The offer to create a year's budget.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Year">The year, as the form sends it.</param>
/// <param name="Title">The empty state's heading.</param>
/// <param name="Message">The empty state's explanation.</param>
/// <param name="Label">The button's text.</param>
public sealed record BudgetCreateOffer(string Action, string Year, string Title, string Message, string Label);

/// <summary>
/// A category's row in the grid, the rows of its lines under it, and its form when it is open.
/// </summary>
/// <param name="Id">The category's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Level">"top" for a top-level category, "child" for a subcategory. The CSS indents a child.</param>
/// <param name="AddChildUrl">The address of the form that adds a subcategory under it, or null for a subcategory, which can't have any.</param>
/// <param name="AddChildLabel">The accessible name of the add-subcategory button.</param>
/// <param name="MenuUrl">The address of the panel that renames, moves or removes it.</param>
/// <param name="MenuLabel">The accessible name of the button that opens that panel.</param>
/// <param name="Lines">Its lines, by name, each with what it plans for the twelve months and the year.</param>
/// <param name="EditUrl">The address of the page with its form open, or closed when it is open; null for a category
/// with subcategories, which holds no lines.</param>
/// <param name="EditLabel">The accessible name of the button that opens or closes its form.</param>
/// <param name="Form">Its form, while it is open; otherwise null.</param>
/// <param name="Actuals">For each month, what its lines recorded plus what is unsorted on it (a category with
/// subcategories adds theirs), such as "1 850.00", or null for a month with nothing to show; null altogether when
/// the plan has no actuals for it.</param>
/// <param name="Unsorted">For each month, the unsorted payments the row counts, such as "500.00", or null for a month
/// with none; null altogether for a category with none in the year. They are its expenses less refunds, and its income
/// once the row is in the income section.</param>
/// <param name="HasChildren">Whether the category has subcategories.</param>
/// <param name="Open">Whether the category shows what is under it: its subcategories, or its lines. Categories are
/// folded unless the address opens them or their form is open.</param>
/// <param name="Shown">Whether the category's own row shows: a top-level category always does, a subcategory while
/// its parent is open.</param>
/// <param name="ToggleUrl">The address that opens the category, or folds it when it is open.</param>
/// <param name="Payslips">The payslips whose net pay sits in the category, each a foldable row of its own.</param>
/// <param name="Rollup">What the category and everything under it plans and records in each month; null until the
/// grid's sections are worked out.</param>
/// <param name="UnsortedAmounts"><paramref name="Unsorted"/> as numbers; null for a category with none.</param>
/// <param name="Section">"income" or "expense": the section of the grid the row is in.</param>
/// <param name="HoldsPayslipLines">Whether some of a payslip's lines are in the category, which the payslip shows in place
/// of the category's own lines; such a category is an income category.</param>
/// <param name="UnsortedIncome">For each month, the unsorted income on it, which becomes <paramref name="Unsorted"/> on
/// its row in the income section; null for a category with none, and on a row that is in a section.</param>
/// <param name="UnsortedIncomeAmounts"><paramref name="UnsortedIncome"/> as numbers; null for a category with none.</param>
public sealed record BudgetCategoryRow(
    Guid Id,
    string Name,
    string Level,
    string? AddChildUrl,
    string? AddChildLabel,
    string MenuUrl,
    string MenuLabel,
    IReadOnlyList<BudgetLineRow> Lines,
    string? EditUrl = null,
    string? EditLabel = null,
    BudgetPlanFormModel? Form = null,
    IReadOnlyList<string?>? Actuals = null,
    IReadOnlyList<string?>? Unsorted = null,
    bool HasChildren = false,
    bool Open = false,
    bool Shown = true,
    string? ToggleUrl = null,
    IReadOnlyList<BudgetPayslipGridRow>? Payslips = null,
    BudgetRollup? Rollup = null,
    IReadOnlyList<decimal?>? UnsortedAmounts = null,
    string Section = BudgetGridSection.ExpenseKey,
    bool HoldsPayslipLines = false,
    IReadOnlyList<string?>? UnsortedIncome = null,
    IReadOnlyList<decimal?>? UnsortedIncomeAmounts = null)
{
    /// <summary>Whether the category has anything to fold: subcategories, payslips or lines.</summary>
    public bool Foldable => HasChildren || Lines.Count > 0 || PayslipRows.Count > 0 || HasUnsorted || UnsortedIncome is not null;

    /// <summary>The payslips whose net pay sits in the category.</summary>
    public IReadOnlyList<BudgetPayslipGridRow> PayslipRows => Payslips ?? [];

    /// <summary>The category's roll-up in a month, or null when there is none to show.</summary>
    public string? PlannedIn(int index) => Rollup?.PlannedText(index);

    /// <summary>Whether the rows under the category show: its own row shows and it is open.</summary>
    public bool ShowsContent => Shown && Open;

    /// <summary>The value of the fold link's aria-expanded: whether the category shows what is under it.</summary>
    public string OpenText => Open ? "true" : "false";

    /// <summary>The category's amount in a month, or null when there is none to show. See <see cref="Actuals"/>.</summary>
    public string? ActualIn(int index) => Actuals is { } actuals && index < actuals.Count ? actuals[index] : null;

    /// <summary>
    /// The category's amount in a month as a link to the payments behind it, or null when there is none to show or the
    /// category has subcategories, whose payments are under theirs.
    /// </summary>
    public BudgetActualCell? PayableActualIn(int index) =>
        !HasChildren && ActualIn(index) is { } text ? new BudgetActualCell(text, "not-known", "Recorded", false) : null;

    /// <summary>What is unsorted on the category in a month, or null when nothing is. See <see cref="Unsorted"/>.</summary>
    public string? UnsortedIn(int index) => Unsorted is { } unsorted && index < unsorted.Count ? unsorted[index] : null;

    /// <summary>Whether the category has an "Unsorted" row under it.</summary>
    public bool HasUnsorted => Unsorted is not null;

    /// <summary>The value of the form button's aria-expanded: whether the form is open.</summary>
    public string Expanded => Form is null ? "false" : "true";

    /// <summary>
    /// The rows for a budget's category tree: each top-level category followed by its subcategories, each with its
    /// lines from the plan, and the form of the category the page has open.
    /// </summary>
    /// <param name="query">The page's state: its year, and the category whose form is open.</param>
    /// <param name="categories">The budget's top-level categories, each with its subcategories.</param>
    /// <param name="plan">The year's plan, or none.</param>
    /// <param name="currentMonth">The current month, which decides the months a form offers.</param>
    /// <param name="formPlan">The plan the forms are filled from, when it isn't the one the grid shows.</param>
    public static IReadOnlyList<BudgetCategoryRow> From(
        BudgetQuery query,
        IReadOnlyList<CategoryDto> categories,
        PlanDto? plan,
        DateOnly currentMonth,
        PlanDto? formPlan = null)
    {
        int year = query.Year;
        Dictionary<Guid, PlanCategoryDto> planned = (plan?.Categories ?? [])
            .ToDictionary(category => category.Id);
        Dictionary<Guid, PlanCategoryDto> formPlanned = formPlan is null
            ? planned
            : formPlan.Categories.ToDictionary(category => category.Id);

        BudgetCategoryRow WithActuals(BudgetCategoryRow row, params Guid[] categoryIds)
        {
            PlanCategoryDto[] held = [.. categoryIds.Select(id => planned.GetValueOrDefault(id)).OfType<PlanCategoryDto>()];
            decimal?[]? spent = planned.TryGetValue(row.Id, out PlanCategoryDto? own) ? UnsortedExpensesOf(own) : null;
            return row with
            {
                Actuals = AmountsOf(held),
                Unsorted = TextsOf(spent),
                UnsortedAmounts = spent,
                UnsortedIncome = TextsOf(own?.UnsortedIncome),
                UnsortedIncomeAmounts = own?.UnsortedIncome
            };
        }

        IReadOnlyList<BudgetLineRow> LinesOf(Guid categoryId, string level) =>
            planned.TryGetValue(categoryId, out PlanCategoryDto? category)
                ? [.. category.Lines.Select(line => BudgetLineRow.From(line, level))]
                : [];

        // A category whose form is open, or has one open under it, folds by closing the form too: it would stay open otherwise
        string ToggleOf(Guid categoryId, bool editInside)
        {
            if (!editInside)
            {
                return query.ToggleOpen(categoryId);
            }

            BudgetQuery withoutForm = query with { Edit = null };
            return withoutForm.IsOpen(categoryId) ? withoutForm.ToggleOpen(categoryId) : withoutForm.Url();
        }

        // Every category has a form, opened by its pencil: a category with lines plans them there, and every category
        // adds lines or subcategories, and is renamed, moved or removed there. The category the form is open for is
        // open, and so is the category above it.
        BudgetCategoryRow WithForm(BudgetCategoryRow row, bool holdsLines, bool open, bool shown, bool editInside)
        {
            BudgetPlanFormModel? form = query.Edit == row.Id
                ? BudgetPlanFormModel.For(
                    query,
                    formPlanned.GetValueOrDefault(row.Id) ?? new PlanCategoryDto(row.Id, row.Name, row.Level == "child" ? Guid.Empty : null, false, []),
                    currentMonth,
                    holdsLines: holdsLines)
                : null;
            return row with
            {
                EditUrl = query.ToggleEdit(row.Id),
                EditLabel = form is null ? $"Edit {row.Name}" : $"Close the form of {row.Name}",
                Form = form,
                Open = open,
                Shown = shown,
                ToggleUrl = ToggleOf(row.Id, editInside)
            };
        }

        return
        [
            .. categories.SelectMany(category =>
            {
                bool topOpen = query.IsOpen(category.Id) || query.Edit == category.Id
                    || category.Children.Any(child => query.Edit == child.Id);

                return new[]
                {
                    WithForm(
                        WithActuals(new BudgetCategoryRow(
                            category.Id,
                            category.Name,
                            "top",
                            BudgetCategoryFormModel.NewUrl(year, category.Id),
                            $"Add a subcategory to {category.Name}",
                            BudgetCategoryPanelModel.Url(year, category.Id),
                            MenuLabelFor(category.Name),
                            LinesOf(category.Id, "top"),
                            HasChildren: category.Children.Count > 0),
                            [category.Id, .. category.Children.Select(child => child.Id)]),
                        category.Children.Count == 0,
                        topOpen,
                        true,
                        query.Edit == category.Id || category.Children.Any(child => query.Edit == child.Id))
                }
                .Concat(category.Children.Select(child => WithForm(
                    WithActuals(new BudgetCategoryRow(
                        child.Id,
                        child.Name,
                        "child",
                        null,
                        null,
                        BudgetCategoryPanelModel.Url(year, child.Id),
                        MenuLabelFor(child.Name),
                        LinesOf(child.Id, "child")),
                        child.Id),
                    true,
                    query.IsOpen(child.Id) || query.Edit == child.Id,
                    topOpen,
                    query.Edit == child.Id)));
            })
        ];
    }

    // A category's month is what its lines recorded (stand-ins counted) in its direction, plus what is unsorted on it
    // in that direction: the same sum as the month table's category row
    private static IReadOnlyList<string?>? AmountsOf(IReadOnlyList<PlanCategoryDto> held)
    {
        PlanLineDto[] lines = [.. held.SelectMany(category => category.Lines).Where(line => line.Actuals is not null)];
        if (lines.Length == 0 && held.All(category => category.Unsorted is null))
        {
            return null;
        }

        bool income = lines.Where(line => line.Direction == LineDirection.Income).Sum(line => line.Total)
            > lines.Where(line => line.Direction != LineDirection.Income).Sum(line => line.Total);
        LineDirection direction = income ? LineDirection.Income : LineDirection.Expense;
        IReadOnlyList<decimal?>[] unsorted =
            [.. held.Select(category => income ? category.UnsortedIncome : UnsortedExpensesOf(category)).OfType<IReadOnlyList<decimal?>>()];

        return
        [
            .. Enumerable.Range(0, 12).Select(index =>
            {
                decimal?[] parts =
                [
                    .. lines.Where(line => line.Direction == direction).Select(line => line.Actuals![index]),
                    .. unsorted.Select(months => months[index])
                ];
                return parts.Any(part => part is not null) ? MoneyFormat.Rand(parts.Sum(part => part ?? 0m)) : null;
            })
        ];
    }

    private static IReadOnlyList<string?>? TextsOf(IReadOnlyList<decimal?>? amounts) =>
        amounts is null ? null : [.. amounts.Select(amount => amount is { } a ? MoneyFormat.Rand(a) : null)];

    // What is unsorted on a category in each month less its income: a month with only income has no unsorted expenses
    private static decimal?[]? UnsortedExpensesOf(PlanCategoryDto category)
    {
        decimal?[] months =
        [
            .. (category.Unsorted ?? []).Select((amount, index) =>
                category.UnsortedIncome?[index] is not { } income ? amount
                : amount == income ? null
                : amount - income)
        ];
        return months.Any(month => month is not null) ? months : null;
    }

    private static string MenuLabelFor(string name) => $"Rename, move or remove {name}";
}

/// <summary>
/// A line's row in the grid, under its category. Its amounts are read-only: they change through the category's form.
/// </summary>
/// <param name="Id">The line's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Under">The level of its category, "top" or "child". The CSS indents the line one step further.</param>
/// <param name="Direction">"income" or "expense". The CSS styles each.</param>
/// <param name="DirectionLabel">"Income" for an income line, shown beside its name; null for an expense.</param>
/// <param name="Months">What it plans for each of the twelve months, January first, such as "2 200.00".</param>
/// <param name="Total">The year's total, such as "26 400.00".</param>
/// <param name="Calculated">For each month, the amount the plan works out beneath an override, such as "2 200.00", or
/// null when the month isn't overridden.</param>
/// <param name="Layers">For each month, the letters naming the layers that shaped its amount, such as "B O", or null
/// when only the baseline applies or nothing has planned the month. See <see cref="BudgetLayerKey"/>.</param>
/// <param name="Was">In a preview, for each month a proposal changes, the plan's own amount, which shows struck
/// through, such as "2 000.00"; null for a month the preview leaves as it is.</param>
/// <param name="WasTotal">In a preview, the plan's own total for the year when a proposal changes it; otherwise null.</param>
/// <param name="ProposedLabel">"New in the proposal" for a line that exists only in a proposal; otherwise null.</param>
/// <param name="TypeLabel">The line type, "Fixed", "Variable", "Event" or "Provision", for the tag beside its name; null when not known.</param>
/// <param name="Note">A short note under its name on what shapes it, such as "Yearly change, seasonal variation"; null when nothing does.</param>
/// <param name="Actuals">For each month, what was recorded against its plan, or null for a month with no actual to show;
/// null altogether for a line a proposal stages.</param>
/// <param name="Amounts">What it plans for each of the twelve months, as numbers, which the roll-ups add.</param>
/// <param name="InHomeLoan">Whether the home loan uses the line, so its name links to the loan's page.</param>
public sealed record BudgetLineRow(
    Guid Id,
    string Name,
    string Under,
    string Direction,
    string? DirectionLabel,
    IReadOnlyList<string> Months,
    string Total,
    IReadOnlyList<string?> Calculated,
    IReadOnlyList<BudgetLayerLetters?> Layers,
    IReadOnlyList<string?>? Was = null,
    string? WasTotal = null,
    string? ProposedLabel = null,
    IReadOnlyList<BudgetActualCell?>? Actuals = null,
    string? TypeLabel = null,
    string? Note = null,
    IReadOnlyList<decimal>? Amounts = null,
    bool InHomeLoan = false)
{
    /// <summary>What the line plans in a month, as a number; 0 when it isn't known.</summary>
    public decimal AmountIn(int index) => Amounts is { } amounts && index < amounts.Count ? amounts[index] : 0m;

    /// <summary>The actual in a month, or null when there is none to show. See <see cref="Actuals"/>.</summary>
    public BudgetActualCell? ActualIn(int index) => Actuals is { } actuals && index < actuals.Count ? actuals[index] : null;

    /// <summary>Whether the line exists only in a proposal: "true" or "false", for the CSS.</summary>
    public string Proposed => ProposedLabel is null ? "false" : "true";

    /// <summary>The plan's own amount in a month a proposal changes, or null. See <see cref="Was"/>.</summary>
    public string? WasIn(int index) => Was is { } was && index < was.Count ? was[index] : null;

    /// <summary>The row for a line in the plan, under a category of a level.</summary>
    public static BudgetLineRow From(PlanLineDto line, string under) => new(
        line.Id,
        line.Name,
        under,
        line.Direction == LineDirection.Income ? "income" : "expense",
        line.Direction == LineDirection.Income ? "Income" : null,
        [.. line.Months.Select(MoneyFormat.Rand)],
        MoneyFormat.Rand(line.Total),
        [.. Enumerable.Range(1, line.Months.Count).Select(month =>
            line.MonthLayers?.FirstOrDefault(layer => layer.Month == month)?.CalculatedAmount is { } calculated
                ? MoneyFormat.Rand(calculated)
                : null)],
        [.. Enumerable.Range(1, line.Months.Count).Select(month =>
            BudgetLayerKey.LettersFor(
                line.MonthLayers?.FirstOrDefault(layer => layer.Month == month)?.Layers,
                line.Percentage is { } percentage ? BudgetPercentageText.Of(percentage) : null))],
        WasOf(line),
        line.StoredMonths is { } stored && stored.Sum() != line.Total ? MoneyFormat.Rand(stored.Sum()) : null,
        line.ProposalId is null ? null : "New in the proposal",
        BudgetActualCell.For(line),
        line.LineType?.ToString(),
        NoteOf(line),
        line.Months,
        line.HomeLoan is not null);

    // The note under a line's name says what shapes it beyond its baseline: the layers its months report, by name. The home loan has
    // a link there instead
    private static string? NoteOf(PlanLineDto line)
    {
        string[] shaping =
        [
            .. BudgetLayerKey.Entries
                .Where(entry => entry.Layer is not ("Baseline" or "Event" or "HomeLoan"))
                .Where(entry => line.MonthLayers?.Any(month => month.Layers.Contains(entry.Layer)) == true)
                .Select(entry => entry.Name.ToLowerInvariant())
        ];
        if (shaping.Length == 0)
        {
            return null;
        }

        string text = string.Join(", ", shaping);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    // A month shows the plan's own amount struck through only where the preview changes what it plans
    private static IReadOnlyList<string?>? WasOf(PlanLineDto line)
    {
        if (line.StoredMonths is not { } stored)
        {
            return null;
        }

        string?[] was =
        [
            .. line.Months.Select((amount, index) =>
                index < stored.Count && stored[index] != amount ? MoneyFormat.Rand(stored[index]) : null)
        ];
        return was.Any(month => month is not null) ? was : null;
    }
}

/// <summary>
/// A month's actual under its planned amount, on a band in its variance colour.
/// </summary>
/// <param name="Text">The amount, such as "1 850.00".</param>
/// <param name="Band">The variance band, for the CSS: "on-plan", "better", "worse", "well-worse" or "not-known".</param>
/// <param name="BandLabel">What the band means, for a screen reader, such as "Worse than planned".</param>
/// <param name="IsStandIn">Whether the amount is the plan standing in because nothing is recorded.</param>
/// <param name="Amount">The amount itself, which the roll-ups add.</param>
public sealed record BudgetActualCell(string Text, string Band, string BandLabel, bool IsStandIn, decimal Amount = 0m)
{
    /// <summary>The value of the cell's data-standin, for the CSS.</summary>
    public string StandIn => IsStandIn ? "true" : "false";

    /// <summary>The label a screen reader hears before the amount: "Actual", or "Stand-in" when the plan stands in.</summary>
    public string Label => IsStandIn ? "Stand-in" : "Actual";

    /// <summary>The cells for a line's twelve months; none for a line with no actuals, such as one a proposal stages.</summary>
    public static IReadOnlyList<BudgetActualCell?>? For(PlanLineDto line)
    {
        if (line.Actuals is not { } actuals)
        {
            return null;
        }

        return
        [
            .. actuals.Select((actual, index) => actual is { } amount
                ? Of(
                    amount,
                    line.Bands is { } bands && index < bands.Count ? bands[index] : VarianceBand.NotKnown,
                    line.StandIns is { } standIns && index < standIns.Count && standIns[index])
                : null)
        ];
    }

    /// <summary>The cell for an amount in a band.</summary>
    public static BudgetActualCell Of(decimal amount, VarianceBand band, bool isStandIn) => new(
        MoneyFormat.Rand(amount),
        band.Name switch
        {
            nameof(VarianceBand.OnPlan) => "on-plan",
            nameof(VarianceBand.Better) => "better",
            nameof(VarianceBand.Worse) => "worse",
            nameof(VarianceBand.WellWorse) => "well-worse",
            _ => "not-known"
        },
        band.Name switch
        {
            nameof(VarianceBand.OnPlan) => "On plan",
            nameof(VarianceBand.Better) => "Better than planned",
            nameof(VarianceBand.Worse) => "Worse than planned",
            nameof(VarianceBand.WellWorse) => "Well worse than planned",
            _ => "Not known yet"
        },
        isStandIn,
        amount);
}

/// <summary>
/// The letters on a planned amount.
/// </summary>
/// <param name="Text">The letters, such as "B O".</param>
/// <param name="Description">The layers they name, for a screen reader, such as "Baseline, override".</param>
/// <param name="Detail">What a layer says about this month beyond its name, such as "Percentage: 10% of Net pay", or null.</param>
public sealed record BudgetLayerLetters(string Text, string Description, string? Detail = null);

/// <summary>
/// The letters that name the layers shaping a planned amount, and the key to them in the rail's "How to read the grid".
/// Letters show only when a layer other than the baseline applies.
/// </summary>
public static class BudgetLayerKey
{
    /// <summary>The layers with a letter, in the order the key and the letters list them.</summary>
    public static IReadOnlyList<BudgetLayerKeyEntry> Entries { get; } =
    [
        new("Baseline", "B", "Baseline", "the amount committed from a month onwards"),
        new("YearlyChange", "Y", "Yearly change", "a rise or fall in the baseline from a month"),
        new("ConditionalChange", "C", "Conditional change", "a rise or fall once a trigger's month comes"),
        new("SeasonalVariation", "S", "Seasonal variation", "a rise or fall in chosen months only"),
        new("Percentage", "P", "Percentage", "worked out as a percentage of another line"),
        new("HomeLoan", "L", "Home loan", "worked out by the home loan"),
        new("WorkedOut", "W", "Worked out", "a payslip's tax from its last known tax, its cash and funds from its package, or its pay from its hourly rate"),
        new("Event", "E", "Event", "an event line's amount for the month"),
        new("Override", "O", "Override", "one month set by hand; the calculated amount sits beneath it")
    ];

    /// <summary>
    /// The letters for a month's layers, or null when there is nothing to show: no layers, only the baseline, or only
    /// layers without a letter.
    /// </summary>
    /// <param name="layers">The layers the plan reports for the month, by name.</param>
    /// <param name="percentage">What the line's percentage says, such as "10% of Net pay"; named in the details when the
    /// month is worked out from it.</param>
    public static BudgetLayerLetters? LettersFor(IReadOnlyList<string>? layers, string? percentage = null)
    {
        if (layers is null)
        {
            return null;
        }

        BudgetLayerKeyEntry[] named =
        [
            .. Entries.Where(entry => layers.Contains(entry.Layer, StringComparer.Ordinal))
        ];

        if (!named.Any(entry => entry.Layer != "Baseline"))
        {
            return null;
        }

        return new BudgetLayerLetters(
            string.Join(' ', named.Select(entry => entry.Letter)),
            string.Join(", ", named.Select(entry => entry.Name.ToLowerInvariant())),
            percentage is not null && layers.Contains("Percentage", StringComparer.Ordinal) ? $"Percentage: {percentage}" : null);
    }
}

/// <summary>
/// One layer in the key.
/// </summary>
/// <param name="Layer">The layer's name as the plan reports it.</param>
/// <param name="Letter">Its letter.</param>
/// <param name="Name">Its name.</param>
/// <param name="Meaning">What it means.</param>
public sealed record BudgetLayerKeyEntry(string Layer, string Letter, string Name, string Meaning);

/// <summary>
/// The inline form that adds a category, with what was typed and what was wrong with it.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Name">The name typed.</param>
/// <param name="ParentId">The chosen parent as the form sends it, or empty for a top-level category.</param>
/// <param name="Parents">The choices for the parent: the budget's top-level categories.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetCategoryFormModel(
    string Action,
    string Name,
    string ParentId,
    IReadOnlyList<MnlOption> Parents,
    FormErrors Errors)
{
    /// <summary>The id of the form's element, which the form and the add-subcategory buttons swap.</summary>
    public const string Id = "budget-category-form";

    /// <summary>The selector of the form's element.</summary>
    public const string HostSelector = "#" + Id;

    /// <summary>The address that adds a category to a year's budget.</summary>
    public static string ActionUrl(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/categories";

    /// <summary>The address of the form, with a parent chosen.</summary>
    public static string NewUrl(int year, Guid parentId) => $"{ActionUrl(year)}/new?parentId={parentId}";

    /// <summary>An empty form for a year's budget.</summary>
    public static BudgetCategoryFormModel Blank(int year, IReadOnlyList<CategoryDto> categories) =>
        new(
            ActionUrl(year),
            string.Empty,
            string.Empty,
            [.. categories.Select(category => new MnlOption(category.Id.ToString(), category.Name))],
            FormErrors.None);

    /// <summary>The same form with what was typed and what was wrong with it.</summary>
    public BudgetCategoryFormModel With(string name, string parentId, FormErrors errors) =>
        this with { Name = name, ParentId = parentId, Errors = errors };
}

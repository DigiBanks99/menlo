using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// One choice in the budget header's view picker: the whole plan, the household, or a member.
/// </summary>
/// <param name="Name">What it is called.</param>
/// <param name="Url">The address of the page showing this view.</param>
/// <param name="IsSelected">Whether it is the view the page shows.</param>
/// <param name="Net">The view's net for the year, such as "-1 200.00", or null while the plan has no lines.</param>
/// <param name="Icon">The icon the view button shows while this is the view.</param>
/// <param name="WasNet">In a preview, the net the stored plan has, when the preview changes it; otherwise null.</param>
public sealed record BudgetViewChoice(string Name, string Url, bool IsSelected, string? Net, MnlIconName Icon, string? WasNet = null)
{
    /// <summary>The value of the net's data-sign: "negative" below zero, otherwise "positive".</summary>
    public string Sign => Net is not null && Net.StartsWith('\u2212') ? "negative" : "positive";
}

/// <summary>
/// The view picker in the budget page's header: the whole plan, the household and each member, each view with its net.
/// </summary>
/// <param name="Choices">The choices, in order.</param>
public sealed record BudgetViewPickerModel(IReadOnlyList<BudgetViewChoice> Choices)
{
    /// <summary>The view the page shows: the selected choice, or the whole plan.</summary>
    public BudgetViewChoice Current => Choices.FirstOrDefault(choice => choice.IsSelected) ?? Choices[0];

    /// <summary>The query value that selects the household view.</summary>
    public const string Household = "household";

    /// <summary>What a rental unit's ID follows in the query value that selects its view.</summary>
    public const string RentalPrefix = "rental:";

    /// <summary>The query value that selects a rental unit's view.</summary>
    public static string RentalValue(Guid rentalUnitId) => $"{RentalPrefix}{rentalUnitId}";

    /// <summary>
    /// The picker for a year.
    /// </summary>
    /// <param name="query">The page's state: each choice keeps it, and changes the view.</param>
    /// <param name="household">The household view, whose member nets fill the picker.</param>
    /// <param name="rentalUnits">The household's rental units' views, each listed after the members with its rental profit.</param>
    /// <param name="planNet">The whole plan's net for the year, shown on its choice; null while the plan has no lines.</param>
    /// <param name="planWasNet">In a preview, the whole plan's stored net when the preview changes it.</param>
    public static BudgetViewPickerModel For(
        BudgetQuery query,
        BudgetViewDto household,
        IReadOnlyList<RentalViewDto>? rentalUnits = null,
        string? planNet = null,
        string? planWasNet = null) => new(
    [
        new BudgetViewChoice("Whole plan", (query with { View = null }).Url(), query.View is null, planNet, MnlIconName.Wallet, planWasNet),
        new BudgetViewChoice(
            "Household",
            (query with { View = Household }).Url(),
            query.View == Household,
            MoneyFormat.Rand(household.Totals.NetPlanned.Sum()),
            MnlIconName.House,
            WasNetOf(household.Totals.NetPlanned, household.Totals.StoredNetPlanned)),
        .. (household.Members ?? []).Select(member =>
        {
            string id = member.MemberId.ToString();
            return new BudgetViewChoice(
                member.Name,
                (query with { View = id }).Url(),
                string.Equals(query.View, id, StringComparison.OrdinalIgnoreCase),
                MoneyFormat.Rand(member.NetPlanned.Sum()),
                MnlIconName.Users,
                WasNetOf(member.NetPlanned, member.StoredNetPlanned));
        }),
        .. (rentalUnits ?? []).Select(unit =>
        {
            string value = RentalValue(unit.RentalUnitId);
            return new BudgetViewChoice(
                unit.Name,
                (query with { View = value }).Url(),
                string.Equals(query.View, value, StringComparison.OrdinalIgnoreCase),
                MoneyFormat.Rand(unit.Months.Sum(month => month.ProfitPlanned)),
                MnlIconName.House,
                WasNetOf(
                    [.. unit.Months.Select(month => month.ProfitPlanned)],
                    [.. unit.Months.Select(month => month.StoredProfitPlanned ?? month.ProfitPlanned)]));
        })
    ]);

    // The stored plan's net for the year, when the preview changes it
    private static string? WasNetOf(IReadOnlyList<decimal> net, IReadOnlyList<decimal>? stored) =>
        stored is not null && stored.Sum() != net.Sum() ? MoneyFormat.Rand(stored.Sum()) : null;
}

/// <summary>
/// A rental unit's view read as the page's other views are: its rental profit is the net, and its lines are the grid's.
/// </summary>
internal static class RentalViewAsView
{
    /// <summary>The rental unit's view in the shape the page shows a view from.</summary>
    public static BudgetViewDto Of(RentalViewDto rental) => new(
        rental.Year,
        null,
        [],
        [.. rental.Lines.Select(line => new ViewLineDto(line.LineId, line.Name, line.CategoryId, line.Direction, line.Planned, line.Actual, line.StoredPlanned, line.ProposalId))],
        new ViewTotalsDto(
            [.. rental.Months.Select(month => month.IncomePlanned)],
            [.. rental.Months.Select(month => month.IncomeActual)],
            [.. rental.Months.Select(month => month.ExpensesPlanned)],
            [.. rental.Months.Select(month => month.ExpensesActual)],
            [.. rental.Months.Select(month => month.ProfitPlanned)],
            [.. rental.Months.Select(month => month.ProfitActual)],
            rental.Months.Any(month => month.StoredIncomePlanned is not null) ? [.. rental.Months.Select(month => month.StoredIncomePlanned ?? month.IncomePlanned)] : null,
            rental.Months.Any(month => month.StoredExpensesPlanned is not null) ? [.. rental.Months.Select(month => month.StoredExpensesPlanned ?? month.ExpensesPlanned)] : null,
            rental.Months.Any(month => month.StoredProfitPlanned is not null) ? [.. rental.Months.Select(month => month.StoredProfitPlanned ?? month.ProfitPlanned)] : null),
        null,
        []);
}

/// <summary>
/// How a personal or household view changes the page: its nets are the month strip's, and its lines are the grid's.
/// </summary>
internal static class BudgetViewGrid
{
    /// <summary>The month tile with the view's net in place of the plan's, and the stored net when a preview changes it.</summary>
    public static BudgetMonthTile WithNet(BudgetMonthTile tile, decimal net, decimal? was = null) =>
        tile with { Net = MoneyFormat.Rand(net), WasNet = was is { } stored && stored != net ? MoneyFormat.Rand(stored) : null };

    /// <summary>
    /// The grid's rows with each category's lines taken from the view: the view's share of each line, and the net pay
    /// of the payslips in it. What is unsorted on a category counts in its row as the view's members paid it, with no
    /// "Unsorted" row. A category's form is the plan's, so the rows have none.
    /// </summary>
    /// <param name="rows">The plan's rows.</param>
    /// <param name="view">The view to show.</param>
    /// <param name="currentMonth">The current month: a month before it is judged against its plan.</param>
    public static IReadOnlyList<BudgetCategoryRow> Apply(IReadOnlyList<BudgetCategoryRow> rows, BudgetViewDto view, DateOnly currentMonth)
    {
        ViewLineDto[] lines =
        [
            .. view.Payslips.SelectMany(payslip => payslip.Lines.Where(line => line.IsNetPay).Select(line => line.Line)),
            .. view.Lines
        ];
        Dictionary<Guid, ViewUnsortedDto> unsorted = view.Unsorted.ToDictionary(category => category.CategoryId);

        return
        [
            .. rows.Select(row => row with
            {
                Lines = [.. lines.Where(line => line.CategoryId == row.Id).Select(line => RowOf(line, row.Level, view.Year, currentMonth))],
                EditUrl = null,
                EditLabel = null,
                Form = null,
                Actuals = null,
                Unsorted = null,
                UnsortedAmounts = AnyOf(unsorted.GetValueOrDefault(row.Id)?.Expenses),
                UnsortedIncome = null,
                UnsortedIncomeAmounts = AnyOf(unsorted.GetValueOrDefault(row.Id)?.Income)
            })
        ];
    }

    /// <summary>
    /// A view's rows as its month table lays them out: by their lines and payslips, without what is unsorted.
    /// </summary>
    /// <param name="rows">The view's rows, from <see cref="Apply"/>.</param>
    public static IReadOnlyList<BudgetCategoryRow> WithoutUnsorted(IReadOnlyList<BudgetCategoryRow> rows) =>
        [.. rows.Select(row => row with { UnsortedAmounts = null, UnsortedIncomeAmounts = null })];

    // A category with only the other kind unsorted has none of this one
    private static IReadOnlyList<decimal?>? AnyOf(IReadOnlyList<decimal?>? months) =>
        months?.Any(month => month is not null) == true ? months : null;

    private static BudgetLineRow RowOf(ViewLineDto line, string under, int year, DateOnly currentMonth)
    {
        bool income = line.Direction == LineDirection.Income.ToString();
        LineDirection direction = income ? LineDirection.Income : LineDirection.Expense;

        string?[]? was = line.StoredPlanned is { } stored
            ? [.. line.Planned.Select((amount, index) => stored[index] != amount ? MoneyFormat.Rand(stored[index]) : null)]
            : null;

        return new BudgetLineRow(
            line.LineId,
            line.Name,
            under,
            income ? "income" : "expense",
            income ? "Income" : null,
            [.. line.Planned.Select(MoneyFormat.Rand)],
            MoneyFormat.Rand(line.Planned.Sum()),
            [.. line.Planned.Select(_ => (string?)null)],
            [.. line.Planned.Select(_ => (BudgetLayerLetters?)null)],
            was,
            line.StoredPlanned is { } storedPlanned && storedPlanned.Sum() != line.Planned.Sum() ? MoneyFormat.Rand(storedPlanned.Sum()) : null,
            line.ProposalId is null ? null : "New in the proposal",
            Actuals:
            [
                .. line.Actual.Select((actual, index) => actual is { } amount
                    ? BudgetActualCell.Of(
                        amount,
                        new DateOnly(year, index + 1, 1) < currentMonth ? VarianceBands.Judge(direction, line.Planned[index], amount) : VarianceBand.NotKnown,
                        false)
                    : null)
            ],
            Amounts: line.Planned);
    }
}

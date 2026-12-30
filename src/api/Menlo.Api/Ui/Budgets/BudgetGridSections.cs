using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// What a row of the grid adds up to in each month: the plan, and what was recorded where something was.
/// </summary>
/// <param name="Planned">The plan in each of the twelve months, January first.</param>
/// <param name="Actual">What was recorded in each month, or null for a month with nothing to show.</param>
public sealed record BudgetRollup(IReadOnlyList<decimal> Planned, IReadOnlyList<decimal?> Actual)
{
    private const int Months = 12;

    /// <summary>Nothing planned and nothing recorded.</summary>
    public static BudgetRollup Empty { get; } = new([.. new decimal[Months]], [.. new decimal?[Months]]);

    /// <summary>The year's plan.</summary>
    public decimal PlannedYear => Planned.Sum();

    /// <summary>What the year recorded: the months that have something added up; null when none has.</summary>
    public decimal? ActualYear => Actual.Any(amount => amount is not null) ? Actual.Sum(amount => amount ?? 0m) : null;

    /// <summary>Whether any month has something recorded.</summary>
    public bool HasActual => Actual.Any(amount => amount is not null);

    /// <summary>The plan in a month, such as "2 200.00".</summary>
    public string PlannedText(int index) => MoneyFormat.Rand(index < Planned.Count ? Planned[index] : 0m);

    /// <summary>The plan for the year.</summary>
    public string PlannedYearText => MoneyFormat.Rand(PlannedYear);

    /// <summary>What a month recorded, or null when nothing did.</summary>
    public string? ActualText(int index) => index < Actual.Count && Actual[index] is { } amount ? MoneyFormat.Rand(amount) : null;

    /// <summary>What the year recorded, or null when nothing did.</summary>
    public string? ActualYearText => ActualYear is { } amount ? MoneyFormat.Rand(amount) : null;

    /// <summary>The sum of roll-ups, month by month.</summary>
    public static BudgetRollup Sum(IEnumerable<BudgetRollup> parts)
    {
        decimal[] planned = new decimal[Months];
        decimal?[] actual = new decimal?[Months];
        foreach (BudgetRollup part in parts)
        {
            for (int i = 0; i < Months; i++)
            {
                planned[i] += part.Planned[i];
                if (part.Actual[i] is { } amount)
                {
                    actual[i] = (actual[i] ?? 0m) + amount;
                }
            }
        }

        return new BudgetRollup(planned, actual);
    }
}

/// <summary>
/// A payslip as a row of the grid, under the category its net pay sits in. Folded it shows its net pay, which is all that
/// counts toward the income; open, it shows the rows of the payslip, none but net pay added to anything.
/// </summary>
/// <param name="Id">The payslip's ID, which the open categories in the address use.</param>
/// <param name="NetPayLineId">The ID of its net pay line.</param>
/// <param name="Name">Its name.</param>
/// <param name="Under">The level of its category, "top" or "child". The CSS indents the row one step further.</param>
/// <param name="Block">Its rows: earnings, company contributions, deductions before tax, taxable income, tax, deductions after tax and net pay.</param>
/// <param name="Net">What its net pay plans in each month.</param>
/// <param name="NetActual">What its net pay recorded in each month, on its band; null for a month with nothing to show.</param>
/// <param name="Open">Whether it shows its rows.</param>
/// <param name="ToggleUrl">The address that opens it, or folds it when it is open.</param>
public sealed record BudgetPayslipGridRow(
    Guid Id,
    Guid NetPayLineId,
    string Name,
    string Under,
    BudgetPayslipBlockModel Block,
    IReadOnlyList<decimal> Net,
    IReadOnlyList<BudgetActualCell?> NetActual,
    bool Open,
    string ToggleUrl)
{
    /// <summary>The value of the fold link's aria-expanded.</summary>
    public string OpenText => Open ? "true" : "false";

    /// <summary>What its net pay plans in a month.</summary>
    public string NetIn(int index) => MoneyFormat.Rand(index < Net.Count ? Net[index] : 0m);

    /// <summary>What its net pay plans for the year.</summary>
    public string NetYear => MoneyFormat.Rand(Net.Sum());

    /// <summary>What its net pay recorded in a month, or null.</summary>
    public BudgetActualCell? ActualIn(int index) => index < NetActual.Count ? NetActual[index] : null;

    /// <summary>What its net pay recorded for the year, or null when no month did.</summary>
    public string? ActualYear => NetActual.Any(cell => cell is not null) ? MoneyFormat.Rand(NetActual.Sum(cell => cell?.Amount ?? 0m)) : null;

    /// <summary>The payslips of a view, as the rows of the categories their net pay sits in. The lines of a payslip
    /// leave the categories' own lines: the payslip shows them.</summary>
    /// <param name="rows">The grid's category rows.</param>
    /// <param name="payslips">The payslips to show.</param>
    /// <param name="query">The page's state, which decides what is open.</param>
    /// <param name="currentMonth">The current month: a month before it is judged against its plan.</param>
    public static IReadOnlyList<BudgetCategoryRow> Attach(
        IReadOnlyList<BudgetCategoryRow> rows,
        IReadOnlyList<ViewPayslipDto> payslips,
        BudgetQuery query,
        DateOnly currentMonth)
    {
        if (payslips.Count == 0)
        {
            return rows;
        }

        HashSet<Guid> payslipLines = [.. payslips.SelectMany(payslip => payslip.Lines.Select(line => line.Line.LineId))];
        HashSet<Guid> categoriesOfPayslipLines = [.. payslips.SelectMany(payslip => payslip.Lines.Select(line => line.Line.CategoryId))];
        HashSet<Guid> shownCategories = [.. rows.Select(row => row.Id)];
        Dictionary<Guid, IReadOnlyList<BudgetLayerLetters?>> layers = rows.SelectMany(row => row.Lines).ToDictionary(line => line.Id, line => line.Layers);

        return
        [
            .. rows.Select(row => row with
            {
                Lines = [.. row.Lines.Where(line => !payslipLines.Contains(line.Id))],
                HoldsPayslipLines = categoriesOfPayslipLines.Contains(row.Id),
                Payslips =
                [
                    .. payslips
                        .Where(payslip => HomeOf(payslip, shownCategories) == row.Id)
                        .OrderBy(payslip => payslip.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(payslip => Of(payslip, row.Level, layers, query, currentMonth))
                ]
            })
        ];
    }

    // The category a payslip's row sits in: the one its earnings are in, so that category rolls up to the payslip's net
    // pay; the category of its net pay when it has no earnings or they sit somewhere the grid doesn't show
    private static Guid HomeOf(ViewPayslipDto payslip, HashSet<Guid> shownCategories)
    {
        Guid net = payslip.Lines.First(line => line.IsNetPay).Line.CategoryId;
        Guid? earnings = payslip.Lines
            .Where(line => !line.IsNetPay && string.Equals(line.Kind, "Earning", StringComparison.OrdinalIgnoreCase) && shownCategories.Contains(line.Line.CategoryId))
            .Select(line => (Guid?)line.Line.CategoryId)
            .FirstOrDefault();

        return earnings ?? net;
    }

    private static BudgetPayslipGridRow Of(
        ViewPayslipDto payslip,
        string under,
        IReadOnlyDictionary<Guid, IReadOnlyList<BudgetLayerLetters?>> layers,
        BudgetQuery query,
        DateOnly currentMonth)
    {
        ViewLineDto net = payslip.Lines.First(line => line.IsNetPay).Line;

        return new BudgetPayslipGridRow(
            payslip.Id,
            net.LineId,
            payslip.Name,
            under,
            BudgetPayslipBlockModel.For(payslip, [], layers),
            net.Planned,
            [
                .. net.Actual.Select((actual, index) => actual is { } amount
                    ? BudgetActualCell.Of(
                        amount,
                        new DateOnly(query.Year, index + 1, 1) < currentMonth ? VarianceBands.Judge(LineDirection.Income, net.Planned[index], amount) : VarianceBand.NotKnown,
                        false)
                    : null)
            ],
            query.IsOpen(payslip.Id),
            query.ToggleOpen(payslip.Id));
    }
}

/// <summary>
/// One direction of the grid: its heading, the category rows under it and its total.
/// </summary>
/// <param name="Key">"income" or "expense".</param>
/// <param name="Heading">What the heading row says, such as "Income".</param>
/// <param name="Rows">The category rows in it, each top-level category followed by its subcategories.</param>
/// <param name="Total">What the section adds up to.</param>
/// <param name="Folded">Whether the section shows only its total.</param>
/// <param name="ToggleUrl">The address that folds the section to its total, or opens it when it is folded.</param>
public sealed record BudgetGridSection(string Key, string Heading, IReadOnlyList<BudgetCategoryRow> Rows, BudgetRollup Total, bool Folded = false, string? ToggleUrl = null)
{
    /// <summary>The section's name in the address's <c>fold</c>: "income" or "expenses".</summary>
    public string FoldKey => Key == IncomeKey ? "income" : "expenses";

    /// <summary>The value of the fold link's aria-expanded.</summary>
    public string OpenText => Folded ? "false" : "true";

    /// <summary>The key of the income section.</summary>
    public const string IncomeKey = "income";

    /// <summary>The key of the expenses section.</summary>
    public const string ExpenseKey = "expense";

    /// <summary>What the total row says, such as "Income total".</summary>
    public string TotalLabel => Key == IncomeKey ? "Income total" : "Expenses total";
}

/// <summary>
/// Splits the grid's category rows into the income and expenses sections, and adds up what is under each row.
/// </summary>
internal static class BudgetGridSections
{
    private static readonly string[] Keys = [BudgetGridSection.IncomeKey, BudgetGridSection.ExpenseKey];

    /// <summary>
    /// The sections of the grid with each row's roll-up. A category is in the section of its lines' direction and
    /// of its unsorted payments; one with both is in both, under the same name, each with its own. A category with no lines
    /// is an expense category.
    /// </summary>
    /// <param name="rows">The grid's category rows, each top-level category followed by its subcategories.</param>
    /// <param name="query">The page's state, which decides which sections are folded.</param>
    public static IReadOnlyList<BudgetGridSection> Build(IReadOnlyList<BudgetCategoryRow> rows, BudgetQuery? query = null)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        IReadOnlyDictionary<string, IReadOnlyList<BudgetCategoryRow>> split = Split(rows);

        return
        [
            .. Keys.Select(key =>
            {
                IReadOnlyList<BudgetCategoryRow> rolled = RollUp(split[key]);
                BudgetRollup total = BudgetRollup.Sum(rolled.Where(row => row.Level == "top").Select(row => row.Rollup!));

                BudgetGridSection section = new(key, key == BudgetGridSection.IncomeKey ? "Income" : "Expenses", rolled, total);

                return query is null ? section : section with { Folded = query.IsFolded(section.FoldKey), ToggleUrl = query.ToggleFold(section.FoldKey) };
            })
        ];
    }

    /// <summary>
    /// The rows of each section, without roll-ups. A category's form opens under the first row it has.
    /// </summary>
    /// <param name="rows">The grid's category rows, each top-level category followed by its subcategories.</param>
    public static IReadOnlyDictionary<string, IReadOnlyList<BudgetCategoryRow>> Split(IReadOnlyList<BudgetCategoryRow> rows)
    {
        Dictionary<string, List<BudgetCategoryRow>> sections = Keys.ToDictionary(key => key, _ => new List<BudgetCategoryRow>());
        HashSet<Guid> formShown = [];

        foreach (BudgetCategoryRow[] group in Groups(rows))
        {
            BudgetCategoryRow top = group[0];
            BudgetCategoryRow[] children = [.. group.Skip(1)];
            bool groupIncome = group.Any(IncomeIn);
            bool groupExpense = group.Any(ExpenseIn);

            foreach (string key in Keys)
            {
                BudgetCategoryRow[] kept = [.. children.Where(child => Holds(child, key, true, groupIncome, groupExpense)).Select(child => In(child, key, formShown))];
                bool holdsOwn = Holds(top, key, children.Length == 0, groupIncome, groupExpense);
                if (!holdsOwn && kept.Length == 0)
                {
                    continue;
                }

                sections[key].Add(In(top, key, formShown) with { HasChildren = kept.Length > 0 });
                sections[key].AddRange(kept);
            }
        }

        return sections.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<BudgetCategoryRow>)pair.Value);
    }

    // A top-level category followed by its subcategories
    private static IEnumerable<BudgetCategoryRow[]> Groups(IReadOnlyList<BudgetCategoryRow> rows)
    {
        List<BudgetCategoryRow> group = [];
        foreach (BudgetCategoryRow row in rows)
        {
            if (row.Level == "top" && group.Count > 0)
            {
                yield return [.. group];
                group = [];
            }

            group.Add(row);
        }

        if (group.Count > 0)
        {
            yield return [.. group];
        }
    }

    // Income: income lines, payslips, payslip lines or unsorted income in the category. Expenses: other lines or other
    // unsorted payments.
    private static bool IncomeIn(BudgetCategoryRow row) =>
        row.Lines.Any(line => line.Direction == "income") || row.PayslipRows.Count > 0 || row.HoldsPayslipLines || row.UnsortedIncomeAmounts is not null;

    private static bool ExpenseIn(BudgetCategoryRow row) =>
        row.Lines.Any(line => line.Direction != "income") || row.UnsortedAmounts is not null;

    // Whether a row has something in a section. A category with nothing at all follows the rest of its group: the section
    // its group's lines are in, when they are all in one. A group with nothing anywhere is an expense group, unless the
    // category's name is the payslip category's.
    private static bool Holds(BudgetCategoryRow row, string key, bool mayBeEmpty, bool groupIncome, bool groupExpense)
    {
        bool income = IncomeIn(row);
        bool expense = ExpenseIn(row);
        bool empty = !income && !expense && row.Lines.Count == 0;
        if (!empty || !mayBeEmpty)
        {
            return key == BudgetGridSection.IncomeKey ? income : expense;
        }

        bool toIncome = groupIncome != groupExpense
            ? groupIncome
            : !groupIncome && string.Equals(row.Name, Menlo.Lib.Budget.Entities.Budget.PayslipCategoryName, StringComparison.OrdinalIgnoreCase);

        return toIncome == (key == BudgetGridSection.IncomeKey);
    }

    private static BudgetCategoryRow In(BudgetCategoryRow row, string key, HashSet<Guid> formShown)
    {
        bool income = key == BudgetGridSection.IncomeKey;
        BudgetPlanFormModel? form = row.Form is not null && formShown.Add(row.Id) ? row.Form : null;

        return row with
        {
            Section = key,
            Lines = [.. row.Lines.Where(line => (line.Direction == "income") == income)],
            Payslips = income ? row.Payslips : [],
            Unsorted = income ? row.UnsortedIncome : row.Unsorted,
            UnsortedAmounts = income ? row.UnsortedIncomeAmounts : row.UnsortedAmounts,
            UnsortedIncome = null,
            UnsortedIncomeAmounts = null,
            Form = form
        };
    }

    // Each row's plan and actual: its own lines, payslips and unsorted payments, and everything under it
    private static IReadOnlyList<BudgetCategoryRow> RollUp(IReadOnlyList<BudgetCategoryRow> rows)
    {
        List<BudgetCategoryRow> rolled = [];
        foreach (BudgetCategoryRow[] group in Groups(rows))
        {
            BudgetCategoryRow[] children = [.. group.Skip(1).Select(child => WithRollup(child, []))];
            BudgetCategoryRow top = WithRollup(group[0], [.. children.Select(child => child.Rollup!)]);

            rolled.Add(top);
            rolled.AddRange(children);
        }

        return rolled;
    }

    private static BudgetCategoryRow WithRollup(BudgetCategoryRow row, IEnumerable<BudgetRollup> below)
    {
        decimal[] planned = new decimal[12];
        decimal?[] actual = new decimal?[12];

        void Add(int month, decimal plan, decimal? recorded)
        {
            planned[month] += plan;
            if (recorded is { } amount)
            {
                actual[month] = (actual[month] ?? 0m) + amount;
            }
        }

        for (int month = 0; month < 12; month++)
        {
            foreach (BudgetLineRow line in row.Lines)
            {
                Add(month, line.AmountIn(month), line.ActualIn(month)?.Amount);
            }

            foreach (BudgetPayslipGridRow payslip in row.PayslipRows)
            {
                Add(month, month < payslip.Net.Count ? payslip.Net[month] : 0m, payslip.ActualIn(month)?.Amount);
            }

            if (row.UnsortedAmounts is { } unsorted && month < unsorted.Count)
            {
                Add(month, 0m, unsorted[month]);
            }
        }

        BudgetRollup rollup = BudgetRollup.Sum([new BudgetRollup(planned, actual), .. below]);

        return row with
        {
            Rollup = rollup,
            Actuals = rollup.HasActual ? [.. Enumerable.Range(0, 12).Select(rollup.ActualText)] : null
        };
    }
}

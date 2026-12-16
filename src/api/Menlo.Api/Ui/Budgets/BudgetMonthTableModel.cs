using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The table of one month that opens in place of the budget grid: the grid's Income and Expenses sections, each with its
/// category tree, folded by default, and its total, with each row's plan, actual, variance and year to date, a line's
/// judgement, and the net: income less expenses.
/// </summary>
/// <param name="Title">The month, such as "March 2026".</param>
/// <param name="StateLabel">What the month's state means: "Frozen", "This month" or "Ahead".</param>
/// <param name="State">"frozen", "current" or "ahead", for the CSS.</param>
/// <param name="CloseUrl">The address that closes the table and shows the grid again.</param>
/// <param name="Rows">The rows that show: each category, its subcategories and its lines while it is open.</param>
/// <param name="Net">The month's net.</param>
public sealed record BudgetMonthTableModel(
    string Title,
    string StateLabel,
    string State,
    string CloseUrl,
    IReadOnlyList<BudgetMonthTableRow> Rows,
    BudgetMonthTableRow Net)
{
    /// <summary>The label of the table's own region, for a screen reader.</summary>
    public string Label => $"{Title} table";

    /// <summary>Whether there is a category to show; with none, the table says so instead.</summary>
    public bool HasRows => Rows.Count > 0;

    /// <summary>The class of the month's Planned and Actual cells: the frozen backdrop, or the current month's borders.</summary>
    public string ColumnClass => State switch
    {
        "frozen" => "month-table__col month-table__col--frozen",
        "current" => "month-table__col month-table__col--now",
        _ => "month-table__col"
    };

    /// <summary>The class of the month's Actual cells: the frozen backdrop; only the Planned column is framed for the current month.</summary>
    public string ActualClass => State == "frozen" ? "month-table__col month-table__col--frozen" : "month-table__col";

    /// <summary>Builds the table from a month's read and the page's category tree.</summary>
    /// <param name="table">The month as the JSON endpoint reads it.</param>
    /// <param name="closeUrl">The address of the page without the month.</param>
    /// <param name="tree">The page's category rows, which decide what shows and fold with the same links as the grid. The
    /// table splits them into the grid's Income and Expenses sections, and adds up each row, section and the net from
    /// the month's lines.</param>
    /// <param name="query">The page's state, which decides which sections are folded to their totals.</param>
    /// <param name="viewName">The name of the view the table is of, such as "Wilco", which the title carries; none on the
    /// whole plan.</param>
    public static BudgetMonthTableModel For(MonthTableDto table, string closeUrl, IReadOnlyList<BudgetCategoryRow>? tree = null, BudgetQuery? query = null, string? viewName = null)
    {
        Dictionary<Guid, MonthCategoryDto> categories = table.Categories.ToDictionary(category => category.Id);
        Dictionary<Guid, MonthLineDto> lines = table.LineTypes.SelectMany(group => group.Lines).ToDictionary(line => line.Id);
        List<BudgetMonthTableRow> rows = [];
        Sum income = Sum.None;
        Sum expenses = Sum.None;

        IReadOnlyDictionary<string, IReadOnlyList<BudgetCategoryRow>> sections = BudgetGridSections.Split(tree ?? []);
        foreach ((string key, string heading) in new[] { (BudgetGridSection.IncomeKey, "Income"), (BudgetGridSection.ExpenseKey, "Expenses") })
        {
            if (tree is not { Count: > 0 })
            {
                break;
            }

            bool folded = query?.IsFolded(key == BudgetGridSection.IncomeKey ? "income" : "expenses") == true;
            string? foldUrl = query?.ToggleFold(key == BudgetGridSection.IncomeKey ? "income" : "expenses");
            if (!folded)
            {
                rows.Add(Heading(heading) with { Foldable = foldUrl is not null, Open = true, ToggleUrl = foldUrl });
            }

            Sum total = Sum.None;
            BudgetCategoryRow[] section = [.. sections[key]];
            for (int index = 0; index < section.Length; index++)
            {
                BudgetCategoryRow row = section[index];
                if (row.Level != "top")
                {
                    continue;
                }

                BudgetCategoryRow[] children = [.. section.Skip(index + 1).TakeWhile(other => other.Level != "top")];
                Dictionary<Guid, Sum> childSums = children.ToDictionary(child => child.Id, child => SumOf(child, table, categories, lines, key));
                Sum own = SumOf(row, table, categories, lines, key);
                Sum all = children.Aggregate(own, (sum, child) => sum + childSums[child.Id]);
                total += all;

                if (folded)
                {
                    continue;
                }

                AddCategory(rows, row, all, categories, lines, table, key);
                foreach (BudgetCategoryRow child in children)
                {
                    AddCategory(rows, child, childSums[child.Id], categories, lines, table, key);
                }
            }

            rows.Add(Total(key == BudgetGridSection.IncomeKey ? "Income total" : "Expenses total", key, total, table.State) with { Foldable = folded, Open = false, ToggleUrl = folded ? foldUrl : null });
            if (key == BudgetGridSection.IncomeKey)
            {
                income = total;
            }
            else
            {
                expenses = total;
            }
        }

        BudgetMonthTableRow net = tree is { Count: > 0 }
            ? NetOf(income, expenses, table.State)
            : FromDto(table.Net, lines.Values.ToArray());

        return new BudgetMonthTableModel(
            viewName is null
                ? new DateOnly(table.Year, table.Month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture)
                : $"{new DateOnly(table.Year, table.Month, 1).ToString("MMMM", CultureInfo.InvariantCulture)}, {viewName}",
            table.State switch
            {
                BudgetMonthState.Frozen => "Frozen",
                BudgetMonthState.Current => "This month",
                _ => "Ahead"
            },
            table.State switch
            {
                BudgetMonthState.Frozen => "frozen",
                BudgetMonthState.Current => "current",
                _ => "ahead"
            },
            closeUrl,
            rows,
            net);
    }

    // The month's figures of a set of lines added up: what only a net pay counts in, and what a payslip's other lines never do
    private sealed record Sum(
        decimal Planned,
        decimal? Actual,
        decimal YearToDatePlanned,
        decimal YearToDateActual,
        bool Recorded,
        bool HasLines,
        bool NotStandIn,
        decimal StoredPlanned,
        decimal StoredYearToDatePlanned)
    {
        public static Sum None { get; } = new(0m, null, 0m, 0m, false, false, false, 0m, 0m);

        public bool StandIn => HasLines && !NotStandIn;

        public static Sum operator +(Sum left, Sum right) => new(
            left.Planned + right.Planned,
            left.Actual is null && right.Actual is null ? null : (left.Actual ?? 0m) + (right.Actual ?? 0m),
            left.YearToDatePlanned + right.YearToDatePlanned,
            left.YearToDateActual + right.YearToDateActual,
            left.Recorded || right.Recorded,
            left.HasLines || right.HasLines,
            left.NotStandIn || right.NotStandIn,
            left.StoredPlanned + right.StoredPlanned,
            left.StoredYearToDatePlanned + right.StoredYearToDatePlanned);

        public static Sum Of(MonthLineDto line) => new(
            line.Planned,
            line.Actual,
            line.YearToDatePlanned,
            line.YearToDateActual,
            line.Actual is not null && !line.IsStandIn,
            true,
            !line.IsStandIn,
            line.ProposalId is null ? line.StoredPlanned ?? line.Planned : 0m,
            line.ProposalId is null ? line.StoredYearToDatePlanned ?? line.YearToDatePlanned : 0m);
    }

    // What a row adds up to by itself: its lines, the net pay of its payslips and, in expenses, what is unsorted on it
    private static Sum SumOf(
        BudgetCategoryRow row,
        MonthTableDto table,
        IReadOnlyDictionary<Guid, MonthCategoryDto> categories,
        IReadOnlyDictionary<Guid, MonthLineDto> lines,
        string key)
    {
        Sum sum = Sum.None;
        foreach (Guid id in row.Lines.Select(line => line.Id).Concat(row.PayslipRows.Select(payslip => payslip.NetPayLineId)))
        {
            if (lines.TryGetValue(id, out MonthLineDto? line))
            {
                sum += Sum.Of(line);
            }
        }

        if (key == BudgetGridSection.ExpenseKey && categories.TryGetValue(row.Id, out MonthCategoryDto? category) && category.Unsorted is { } unsorted)
        {
            decimal toDate = row.UnsortedAmounts is { } months ? months.Take(table.Month).Sum(amount => amount ?? 0m) : unsorted;
            sum += new Sum(0m, unsorted, 0m, toDate, true, false, true, 0m, 0m);
        }

        return sum;
    }

    private static void AddCategory(
        List<BudgetMonthTableRow> rows,
        BudgetCategoryRow row,
        Sum sum,
        IReadOnlyDictionary<Guid, MonthCategoryDto> categories,
        IReadOnlyDictionary<Guid, MonthLineDto> lines,
        MonthTableDto table,
        string key)
    {
        if (!row.Shown || !categories.ContainsKey(row.Id))
        {
            return;
        }

        LineDirection direction = key == BudgetGridSection.IncomeKey ? LineDirection.Income : LineDirection.Expense;
        rows.Add(Category(row, sum, direction, table.State));
        if (!row.ShowsContent)
        {
            return;
        }

        foreach (BudgetPayslipGridRow payslip in row.PayslipRows)
        {
            if (!lines.TryGetValue(payslip.NetPayLineId, out MonthLineDto? net))
            {
                continue;
            }

            rows.Add(Payslip(payslip, net, row.Level));
            if (!payslip.Open)
            {
                continue;
            }

            foreach (BudgetPayslipGroup group in payslip.Block.Groups)
            {
                if (group.Rows.Count > 0 && !group.Rows[0].IsTotal)
                {
                    rows.Add(Info("payslip-heading", group.Heading, string.Empty, row.Level));
                }

                foreach (BudgetPayslipRow detail in group.Rows)
                {
                    rows.Add(Info("payslip-line", detail.Label, detail.Months[table.Month - 1], row.Level, detail.Kind, detail.IsTotal));
                }
            }
        }

        foreach (BudgetLineRow line in row.Lines)
        {
            if (lines.TryGetValue(line.Id, out MonthLineDto? read))
            {
                rows.Add(Line(line, read));
            }
        }

        if (key == BudgetGridSection.ExpenseKey && categories.TryGetValue(row.Id, out MonthCategoryDto? category) && category.Unsorted is { } unsorted)
        {
            rows.Add(Unsorted(row.Level, unsorted));
        }
    }

    private static BudgetMonthTableRow Heading(string name) => new(
        "section",
        name,
        string.Empty,
        null,
        null,
        string.Empty,
        string.Empty,
        BudgetActualCell.Of(0, VarianceBand.NotKnown, isStandIn: false));

    // A band for a total: judged on a month that is over, and by what is certain in the current month
    private static VarianceBand BandOf(BudgetMonthState state, bool recorded, LineDirection direction, decimal planned, decimal actual) => state switch
    {
        BudgetMonthState.Frozen when recorded => VarianceBands.Judge(direction, planned, actual),
        BudgetMonthState.Current when recorded => VarianceBands.JudgeCurrentMonth(direction, planned, actual),
        _ => VarianceBand.NotKnown
    };

    private static BudgetMonthTableRow Category(BudgetCategoryRow row, Sum sum, LineDirection direction, BudgetMonthState state) =>
        Rolled(row.Level, row.Name, sum, direction, state) with
        {
            Foldable = row.Foldable,
            Open = row.Open,
            ToggleUrl = row.ToggleUrl
        };

    private static BudgetMonthTableRow Total(string name, string key, Sum sum, BudgetMonthState state) =>
        Rolled("section-total", name, sum, key == BudgetGridSection.IncomeKey ? LineDirection.Income : LineDirection.Expense, state);

    private static BudgetMonthTableRow Rolled(string kind, string name, Sum sum, LineDirection direction, BudgetMonthState state)
    {
        decimal actual = sum.Actual ?? 0m;
        VarianceBand band = BandOf(state, sum.Recorded, direction, sum.Planned, actual);

        return new BudgetMonthTableRow(
            kind,
            name,
            MoneyFormat.Rand(sum.Planned),
            BudgetActualCell.Of(actual, band, sum.StandIn),
            sum.StandIn ? null : Signed(actual - sum.Planned),
            MoneyFormat.Rand(sum.YearToDatePlanned),
            MoneyFormat.Rand(sum.YearToDateActual),
            BudgetActualCell.Of(0, band, isStandIn: false),
            PlannedWas: WasOf(sum.StoredPlanned, sum.Planned),
            YearToDatePlannedWas: WasOf(sum.StoredYearToDatePlanned, sum.YearToDatePlanned));
    }

    // The stored figure, shown struck through, only where a preview changes it
    private static string? WasOf(decimal? stored, decimal planned) => stored is { } was && was != planned ? MoneyFormat.Rand(was) : null;

    // The net: income less expenses, in the month and to date
    private static BudgetMonthTableRow NetOf(Sum income, Sum expenses, BudgetMonthState state)
    {
        decimal planned = income.Planned - expenses.Planned;
        decimal actual = (income.Actual ?? 0m) - (expenses.Actual ?? 0m);
        bool recorded = income.Recorded || expenses.Recorded;
        bool standIn = (income + expenses).StandIn;

        // The net is judged on a month that is over, and stays grey while it is open
        VarianceBand band = state == BudgetMonthState.Frozen && recorded ? VarianceBands.Judge(LineDirection.Income, planned, actual) : VarianceBand.NotKnown;

        return new BudgetMonthTableRow(
            "net",
            "Net",
            MoneyFormat.Rand(planned),
            BudgetActualCell.Of(actual, band, standIn),
            standIn ? null : Signed(actual - planned),
            MoneyFormat.Rand(income.YearToDatePlanned - expenses.YearToDatePlanned),
            MoneyFormat.Rand(income.YearToDateActual - expenses.YearToDateActual),
            BudgetActualCell.Of(0, band, isStandIn: false),
            PlannedWas: WasOf(income.StoredPlanned - expenses.StoredPlanned, planned),
            YearToDatePlannedWas: WasOf(
                income.StoredYearToDatePlanned - expenses.StoredYearToDatePlanned,
                income.YearToDatePlanned - expenses.YearToDatePlanned));
    }

    // Without a category tree there is nothing to add up: the month's own net, as the read has it
    private static BudgetMonthTableRow FromDto(MonthNetDto net, MonthLineDto[] all)
    {
        bool netStandIn = all.Length > 0 && all.All(line => line.IsStandIn);

        return new BudgetMonthTableRow(
            "net",
            "Net",
            MoneyFormat.Rand(net.Planned),
            BudgetActualCell.Of(net.Actual, net.Band, netStandIn),
            netStandIn ? null : Signed(net.Variance),
            MoneyFormat.Rand(net.YearToDatePlanned),
            MoneyFormat.Rand(net.YearToDateActual),
            BudgetActualCell.Of(0, net.Band, isStandIn: false),
            PlannedWas: WasOf(net.StoredPlanned, net.Planned),
            YearToDatePlannedWas: WasOf(net.StoredYearToDatePlanned, net.YearToDatePlanned));
    }

    // A payslip's row is its net pay, judged like a line; the rows under it are its parts, for information
    private static BudgetMonthTableRow Payslip(BudgetPayslipGridRow payslip, MonthLineDto net, string under)
    {
        BudgetActualCell band = BudgetActualCell.Of(0, net.Band, isStandIn: false);

        return new BudgetMonthTableRow(
            "payslip",
            payslip.Name,
            MoneyFormat.Rand(net.Planned),
            net.Actual is { } actual ? BudgetActualCell.Of(actual, net.Band, net.IsStandIn) : null,
            net.Variance is { } variance && !net.IsStandIn ? Signed(variance) : null,
            MoneyFormat.Rand(net.YearToDatePlanned),
            MoneyFormat.Rand(net.YearToDateActual),
            band,
            Foldable: true,
            Open: payslip.Open,
            ToggleUrl: payslip.ToggleUrl,
            Under: under,
            Judgement: net.IsStandIn ? null : net.Text is { } text ? RandsIn(text) : band.BandLabel,
            HasText: !net.IsStandIn && net.Text is not null,
            PlannedWas: WasOf(net.StoredPlanned, net.Planned),
            YearToDatePlannedWas: WasOf(net.StoredYearToDatePlanned, net.YearToDatePlanned));
    }

    private static BudgetMonthTableRow Info(string kind, string name, string planned, string under, string? detail = null, bool isTotal = false) => new(
        kind,
        name,
        planned,
        null,
        null,
        string.Empty,
        string.Empty,
        BudgetActualCell.Of(0, VarianceBand.NotKnown, isStandIn: false),
        Under: under,
        DetailKind: detail,
        IsTotal: isTotal);

    private static BudgetMonthTableRow Line(BudgetLineRow row, MonthLineDto line)
    {
        BudgetActualCell band = BudgetActualCell.Of(0, line.Band, isStandIn: false);

        return new BudgetMonthTableRow(
            "line",
            line.Name,
            MoneyFormat.Rand(line.Planned),
            line.Actual is { } actual ? BudgetActualCell.Of(actual, line.Band, line.IsStandIn) : null,
            line.Variance is { } variance && !line.IsStandIn ? Signed(variance) : null,
            MoneyFormat.Rand(line.YearToDatePlanned),
            MoneyFormat.Rand(line.YearToDateActual),
            band,
            Under: row.Under,
            TypeLabel: row.TypeLabel,
            Note: row.Note,
            Judgement: line.IsStandIn ? null : line.Text is { } text ? RandsIn(text) : band.BandLabel,
            HasText: !line.IsStandIn && line.Text is not null,
            PlannedWas: WasOf(line.StoredPlanned, line.Planned),
            YearToDatePlannedWas: WasOf(line.StoredYearToDatePlanned, line.YearToDatePlanned),
            ProposedLabel: line.ProposalId is null ? null : "New in the proposal");
    }

    // The judgement's amounts come as "R1 270"; they show as the table's other amounts do, "R 1 270.00"
    private static string RandsIn(string text) => System.Text.RegularExpressions.Regex.Replace(
        text,
        @"R(\d+(?: \d{3})*(?:\.\d+)?)",
        match => MoneyFormat.Rand(decimal.Parse(match.Groups[1].Value.Replace(" ", string.Empty), CultureInfo.InvariantCulture)));

    // What is unsorted on a category in the month: it counts in the category's actual, but has no plan of its own
    private static BudgetMonthTableRow Unsorted(string under, decimal amount) => new(
        "unsorted",
        "Unsorted",
        string.Empty,
        BudgetActualCell.Of(amount, VarianceBand.NotKnown, isStandIn: false),
        null,
        string.Empty,
        string.Empty,
        BudgetActualCell.Of(0, VarianceBand.NotKnown, isStandIn: false),
        Under: under);

    // The variance with its sign: "+R 150.00", "−R 150.00" or "±R 0.00" when the actual is the plan
    private static string Signed(decimal variance) => variance switch
    {
        > 0 => "+" + MoneyFormat.Rand(variance),
        < 0 => MoneyFormat.Rand(variance),
        _ => "±" + MoneyFormat.Rand(0m)
    };
}

/// <summary>
/// A row of a month's table: a category, a line, what is unsorted, or the net. Amounts are formatted, ready to show.
/// </summary>
/// <param name="Kind">"section" for the heading of Income or Expenses, "section-total" for its total, "top" or "child" for a
/// category, "payslip" for a payslip and "payslip-heading" or "payslip-line" for what is in it, "line", "unsorted" or
/// "net". The CSS styles each.</param>
/// <param name="Name">The name.</param>
/// <param name="Planned">What it plans for the month; empty for what is unsorted.</param>
/// <param name="Actual">Its actual on its band; null when an unsorted split turns a line's stand-in off.</param>
/// <param name="Variance">The actual less the plan, signed; null when there is no actual.</param>
/// <param name="YearToDatePlanned">What it plans from January to the month; empty for what is unsorted.</param>
/// <param name="YearToDateActual">Its actuals from January to the month; empty for what is unsorted.</param>
/// <param name="Band">Its band, for the colours, with what it means in words, such as "Worse than planned".</param>
/// <param name="Foldable">For a category, whether it has anything to fold.</param>
/// <param name="Open">For a category, whether it shows what is under it.</param>
/// <param name="ToggleUrl">For a category, the address that opens it, or folds it when it is open.</param>
/// <param name="Under">For a line or what is unsorted, the level of its category, "top" or "child".</param>
/// <param name="TypeLabel">For a line, its type, such as "Fixed".</param>
/// <param name="Note">For a line, a short note on what shapes it.</param>
/// <param name="Judgement">For a line, how it is doing: what is off, or its band in words when there is nothing to say.</param>
/// <param name="HasText">Whether <paramref name="Judgement"/> is what is off, not just the band in words.</param>
/// <param name="DetailKind">For a payslip's line, its kind, such as "earning"; "taxable" or "net" for its totals.</param>
/// <param name="IsTotal">For a payslip's line, whether it is a total: taxable income or net pay.</param>
/// <param name="PlannedWas">In a preview, the plan's own planned amount, shown struck through, when a proposal changes it;
/// otherwise null.</param>
/// <param name="YearToDatePlannedWas">In a preview, the plan's own year-to-date planned amount when a proposal changes
/// it; otherwise null.</param>
/// <param name="ProposedLabel">"New in the proposal" for a line that exists only in a proposal; otherwise null.</param>
public sealed record BudgetMonthTableRow(
    string Kind,
    string Name,
    string Planned,
    BudgetActualCell? Actual,
    string? Variance,
    string YearToDatePlanned,
    string YearToDateActual,
    BudgetActualCell Band,
    bool Foldable = false,
    bool Open = false,
    string? ToggleUrl = null,
    string? Under = null,
    string? TypeLabel = null,
    string? Note = null,
    string? Judgement = null,
    bool HasText = false,
    string? DetailKind = null,
    bool IsTotal = false,
    string? PlannedWas = null,
    string? YearToDatePlannedWas = null,
    string? ProposedLabel = null)
{
    /// <summary>Whether the row has figures of its own to judge: a heading and a payslip's information rows have none.</summary>
    public bool HasFigures => Kind is not ("section" or "payslip-heading" or "payslip-line");

    /// <summary>Whether the row sums up a section, a category or the net: it has no type or judgement of its own.</summary>
    public bool IsSum => Kind is "top" or "child" or "section-total" or "net";

    /// <summary>The value of the fold link's aria-expanded.</summary>
    public string OpenText => Open ? "true" : "false";

    /// <summary>Whether the row is a category.</summary>
    public bool IsCategory => Kind is "top" or "child";

    /// <summary>The colour of the variance and judgement, from the band: "success", "info", "warning" or "error"; none when not known.</summary>
    public string? Tone => Band.Band switch
    {
        "on-plan" => "success",
        "better" => "info",
        "worse" => "warning",
        "well-worse" => "error",
        _ => null
    };
}

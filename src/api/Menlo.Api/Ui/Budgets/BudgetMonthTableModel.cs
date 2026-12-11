using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The table of one month that opens in place of the budget grid: the grid's category tree, folded by default, with each
/// category's and line's plan, actual, variance and year to date, a line's judgement, and the net.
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
    /// <param name="tree">The page's category rows, which decide what shows and fold with the same links as the grid.</param>
    public static BudgetMonthTableModel For(MonthTableDto table, string closeUrl, IReadOnlyList<BudgetCategoryRow>? tree = null)
    {
        Dictionary<Guid, MonthCategoryDto> categories = table.Categories.ToDictionary(category => category.Id);
        Dictionary<Guid, MonthLineDto> lines = table.LineTypes.SelectMany(group => group.Lines).ToDictionary(line => line.Id);
        List<BudgetMonthTableRow> rows = [];

        foreach (BudgetCategoryRow row in tree ?? [])
        {
            if (!row.Shown || !categories.TryGetValue(row.Id, out MonthCategoryDto? category))
            {
                continue;
            }

            rows.Add(Category(row, category, StandsIn(table, category)));
            if (!row.ShowsContent)
            {
                continue;
            }

            foreach (BudgetLineRow line in row.Lines)
            {
                if (lines.TryGetValue(line.Id, out MonthLineDto? read))
                {
                    rows.Add(Line(line, read));
                }
            }

            if (category.Unsorted is { } unsorted)
            {
                rows.Add(Unsorted(row.Level, unsorted));
            }
        }

        MonthLineDto[] all = [.. lines.Values];
        bool netStandIn = all.Length > 0 && all.All(line => line.IsStandIn);

        return new BudgetMonthTableModel(
            new DateOnly(table.Year, table.Month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture),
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
            new BudgetMonthTableRow(
                "net",
                "Net",
                MoneyFormat.Rand(table.Net.Planned),
                BudgetActualCell.Of(table.Net.Actual, table.Net.Band, netStandIn),
                netStandIn ? null : Signed(table.Net.Variance),
                MoneyFormat.Rand(table.Net.YearToDatePlanned),
                MoneyFormat.Rand(table.Net.YearToDateActual),
                BudgetActualCell.Of(0, table.Net.Band, isStandIn: false)));
    }

    // A category's actual is only the plan standing in when every line under it, in it or its subcategories, stands in
    // and nothing is unsorted on it
    private static bool StandsIn(MonthTableDto table, MonthCategoryDto category)
    {
        if (category.Unsorted is not null)
        {
            return false;
        }

        HashSet<Guid> ids = [category.Id, .. table.Categories.Where(other => other.ParentId == category.Id).Select(other => other.Id)];
        MonthLineDto[] under = [.. table.LineTypes.SelectMany(group => group.Lines).Where(line => ids.Contains(line.CategoryId))];
        return under.Length > 0 && under.All(line => line.IsStandIn);
    }

    private static BudgetMonthTableRow Category(BudgetCategoryRow row, MonthCategoryDto category, bool standIn) => new(
        row.Level,
        category.Name,
        MoneyFormat.Rand(category.Planned),
        BudgetActualCell.Of(category.Actual, category.Band, standIn),
        standIn ? null : Signed(category.Variance),
        MoneyFormat.Rand(category.YearToDatePlanned),
        MoneyFormat.Rand(category.YearToDateActual),
        BudgetActualCell.Of(0, category.Band, isStandIn: false),
        Foldable: row.Foldable,
        Open: row.Open,
        ToggleUrl: row.ToggleUrl);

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
            HasText: !line.IsStandIn && line.Text is not null);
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
/// <param name="Kind">"top" or "child" for a category, "line", "unsorted" or "net". The CSS styles each.</param>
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
    bool HasText = false)
{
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

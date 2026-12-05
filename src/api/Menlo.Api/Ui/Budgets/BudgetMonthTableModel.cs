using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The table of one month that opens in place of the budget grid: each line's plan, actual, variance and year to date
/// with its judgement and short text, grouped by line type, then each category and the net.
/// </summary>
/// <param name="Title">The month, such as "March 2026".</param>
/// <param name="StateLabel">What the month's state means: "Frozen", "This month" or "Ahead".</param>
/// <param name="State">"frozen", "current" or "ahead", for the CSS.</param>
/// <param name="CloseUrl">The address that closes the table and shows the grid again.</param>
/// <param name="Groups">The lines per line type, in the order fixed, variable, provision, event.</param>
/// <param name="Categories">Each category, a top-level one followed by its subcategories.</param>
/// <param name="Net">The month's net.</param>
public sealed record BudgetMonthTableModel(
    string Title,
    string StateLabel,
    string State,
    string CloseUrl,
    IReadOnlyList<BudgetMonthTableGroup> Groups,
    IReadOnlyList<BudgetMonthTableRow> Categories,
    BudgetMonthTableRow Net)
{
    /// <summary>The label of the table's own heading, for a screen reader.</summary>
    public string Label => $"{Title} table";

    /// <summary>Whether there is a line to show; with none, the table says so instead.</summary>
    public bool HasLines => Groups.Count > 0;

    /// <summary>Builds the table from a month's read.</summary>
    /// <param name="table">The month as the JSON endpoint reads it.</param>
    /// <param name="closeUrl">The address of the page without the month.</param>
    public static BudgetMonthTableModel For(MonthTableDto table, string closeUrl)
    {
        static BudgetMonthTableRow Category(MonthCategoryDto category) => new(
            category.Name,
            category.ParentId is null ? 0 : 1,
            MoneyFormat.Number(category.Planned),
            BudgetActualCell.Of(category.Actual, category.Band, isStandIn: false),
            MoneyFormat.Number(category.Variance),
            MoneyFormat.Number(category.YearToDatePlanned),
            MoneyFormat.Number(category.YearToDateActual),
            BandOf(category.Band).Label,
            BandOf(category.Band).Band,
            category.Text);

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
            [
                .. table.LineTypes.Select(group => new BudgetMonthTableGroup(
                    LabelOf(group.LineType),
                    [.. group.Lines.Select(Line)]))
            ],
            [.. table.Categories.Select(Category)],
            new BudgetMonthTableRow(
                "Net",
                0,
                MoneyFormat.Number(table.Net.Planned),
                BudgetActualCell.Of(table.Net.Actual, table.Net.Band, isStandIn: false),
                MoneyFormat.Number(table.Net.Variance),
                MoneyFormat.Number(table.Net.YearToDatePlanned),
                MoneyFormat.Number(table.Net.YearToDateActual),
                BandOf(table.Net.Band).Label,
                BandOf(table.Net.Band).Band,
                null));
    }

    private static BudgetMonthTableRow Line(MonthLineDto line)
    {
        (string band, string label) = BandOf(line.Band);

        return new BudgetMonthTableRow(
            line.Name,
            0,
            MoneyFormat.Number(line.Planned),
            line.Actual is { } actual ? BudgetActualCell.Of(actual, line.Band, line.IsStandIn) : null,
            line.Variance is { } variance ? MoneyFormat.Number(variance) : null,
            MoneyFormat.Number(line.YearToDatePlanned),
            MoneyFormat.Number(line.YearToDateActual),
            label,
            band,
            line.Text);
    }

    // The band's name for the CSS and its words for a screen reader, as the grid's cells have them
    private static (string Band, string Label) BandOf(VarianceBand band)
    {
        BudgetActualCell cell = BudgetActualCell.Of(0, band, isStandIn: false);
        return (cell.Band, cell.BandLabel);
    }

    private static string LabelOf(LineType type) => type switch
    {
        LineType.Fixed => "Fixed",
        LineType.Variable => "Variable",
        LineType.Provision => "Provisions",
        _ => "Events"
    };
}

/// <summary>
/// The lines of one line type in a month's table.
/// </summary>
/// <param name="Label">The line type, such as "Fixed".</param>
/// <param name="Rows">Its lines, by name.</param>
public sealed record BudgetMonthTableGroup(string Label, IReadOnlyList<BudgetMonthTableRow> Rows);

/// <summary>
/// A row of a month's table: a line, a category or the net. Amounts are formatted, ready to show.
/// </summary>
/// <param name="Name">The line's, category's or net's name.</param>
/// <param name="Level">0, or 1 for a subcategory, which the CSS indents.</param>
/// <param name="Planned">What it plans for the month.</param>
/// <param name="Actual">Its actual on its band; null when an unsorted split turns the stand-in off.</param>
/// <param name="Variance">The actual less the plan; null when there is no actual.</param>
/// <param name="YearToDatePlanned">What it plans from January to the month.</param>
/// <param name="YearToDateActual">Its actuals from January to the month.</param>
/// <param name="BandLabel">What its band means, such as "Worse than planned".</param>
/// <param name="Band">Its band, for the CSS: "on-plan", "better", "worse", "well-worse" or "not-known".</param>
/// <param name="Text">What is off, or null when there is nothing to say.</param>
public sealed record BudgetMonthTableRow(
    string Name,
    int Level,
    string Planned,
    BudgetActualCell? Actual,
    string? Variance,
    string YearToDatePlanned,
    string YearToDateActual,
    string BandLabel,
    string Band,
    string? Text);

using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Ui.Charts;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The chart of a line over the years.
/// </summary>
/// <param name="Title">What it shows.</param>
/// <param name="Months">Its months, in words.</param>
/// <param name="Years">The label of each January, by the month's position.</param>
/// <param name="Series">What was recorded and what was planned.</param>
/// <param name="Marks">The changes with a known cause.</param>
public sealed record LineFiguresChart(
    string Title,
    IReadOnlyList<string> Months,
    IReadOnlyDictionary<int, string> Years,
    IReadOnlyList<MnlChartSeries> Series,
    IReadOnlyList<MnlChartMark> Marks);

/// <summary>
/// A month in the table.
/// </summary>
/// <param name="Name">The month and year.</param>
/// <param name="Recorded">What was recorded, or <see langword="null"/> when the month isn't covered.</param>
/// <param name="Planned">What was planned.</param>
public sealed record LineFiguresMonth(string Name, string? Recorded, string? Planned);

/// <summary>
/// What the page of a line over the years shows.
/// </summary>
/// <param name="Name">The line's name.</param>
/// <param name="Category">The category it is in.</param>
/// <param name="BackUrl">The way back to Insights.</param>
/// <param name="BudgetUrl">The line on the budget page.</param>
/// <param name="Others">The other lines of its category.</param>
/// <param name="Chart">The chart, or <see langword="null"/> when no month is covered.</param>
/// <param name="Changes">The changes with a known cause that the chart marks, in sentences.</param>
/// <param name="Figures">What it comes to now, the change on the year before and inflation.</param>
/// <param name="Months">Every month, the oldest first.</param>
public sealed record LineFiguresPageModel(
    string Name,
    string Category,
    string BackUrl,
    string BudgetUrl,
    IReadOnlyList<MnlStoryLink> Others,
    LineFiguresChart? Chart,
    IReadOnlyList<string> Changes,
    IReadOnlyList<MnlFigure> Figures,
    IReadOnlyList<LineFiguresMonth> Months)
{
    /// <summary>How many years the chart shows. The table has every one.</summary>
    public const int YearsInChart = 5;

    /// <summary>Writes the page.</summary>
    /// <param name="figures">The line.</param>
    /// <param name="back">The way back to Insights.</param>
    public static LineFiguresPageModel Of(LineFigures figures, string back)
    {
        LineOverYears line = figures.Line;
        HistoryCategory category = line.Budget.Categories.Single(category => category.Id == line.Line.CategoryId);
        List<MonthFigures> charted = line.Months.Count == 0 ? [] : [.. line.Months.Where(month => month.Month.Year > line.Months[^1].Month.Year - YearsInChart)];
        List<LineChange> changes = [.. line.Changes.Where(change => charted.Count > 0 && change.Month >= charted[0].Month)];

        return new LineFiguresPageModel(
            line.Line.Name,
            category.FullName,
            back,
            BudgetLinks.Line(
                line.Budget.Year,
                [.. new[] { category.ParentId, category.Id }.OfType<CategoryId>().Select(id => id.Value)],
                line.Line.Id.Value),
            [
                .. line.Budget.Lines
                    .Where(other => other.CategoryId == category.Id && other.Id != line.Line.Id)
                    .OrderBy(other => other.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(other => new MnlStoryLink(other.Name, LineFiguresLink.To(other.Id, back)))
            ],
            charted.Count == 0 ? null : ChartOf(line.Line.Name, charted, changes),
            [.. changes.Select(Sentence)],
            line.Level is { } level ? [.. FiguresOf(level, figures.Inflation)] : [],
            [
                .. line.Months.Select(month => new LineFiguresMonth(
                    MonthOf(month.Month),
                    month.Recorded is { } recorded ? MoneyFormat.Rand(recorded) : null,
                    month.Planned is { } planned ? MoneyFormat.Rand(planned) : null))
            ]);
    }

    private static LineFiguresChart ChartOf(string name, List<MonthFigures> months, List<LineChange> changes) => new(
        $"{name} from {MonthOf(months[0].Month)} to {MonthOf(months[^1].Month)}, recorded and planned",
        [.. months.Select(month => MonthOf(month.Month))],
        months.Index().Where(month => month.Item.Month.Month == 1).ToDictionary(month => month.Index, month => Text(month.Item.Month.Year)),
        [
            new MnlChartSeries("Recorded", [.. months.Select(month => month.Recorded)]),
            new MnlChartSeries("Planned", [.. months.Select(month => month.Planned)]) { IsDashed = true }
        ],
        [
            .. changes
                .GroupBy(change => change.Month)
                .Select(month => new MnlChartMark(months.FindIndex(charted => charted.Month == month.Key), string.Join("; ", month.Select(Sentence))))
        ]);

    private static IEnumerable<MnlFigure> FiguresOf(LineLevel level, Inflation? inflation)
    {
        string month = level.Month is { } only ? $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(only)} " : string.Empty;
        yield return new MnlFigure(level.Month is null ? $"A month in {Text(level.Year)}" : $"In {month}{Text(level.Year)}", MoneyFormat.WholeRand(level.Now));

        if (level.ChangePercent is { } change)
        {
            yield return new MnlFigure($"Change on {month}{Text(level.Year - 1)}", $"{(Math.Round(change, 1) > 0m ? "+" : string.Empty)}{Percent(Math.Round(change, 1))}");
        }

        if (inflation is not null)
        {
            yield return new MnlFigure(
                inflation.CountsFrom.Year < level.Year ? $"Inflation of {Text(inflation.CountsFrom.Year)}" : "Inflation",
                Percent(inflation.Percent));
        }
    }

    private static string Sentence(LineChange change) => $"{MonthOf(change.Month)}: " + change.Cause switch
    {
        TypedAmount typed => $"a new amount of {MoneyFormat.WholeRand(typed.Amount)}",
        KnownChange { Trigger: { } trigger } happened => $"\"{trigger}\" happened, a change of {Much(happened)}",
        KnownChange yearly => $"yearly change of {Much(yearly)}"
    };

    private static string Much(KnownChange change) => change.Percent is { } percent ? Percent(percent) : MoneyFormat.WholeRand(change.Amount.GetValueOrDefault());

    private static string Percent(decimal percent) => (percent < 0m ? "−" : string.Empty) + Math.Abs(percent).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private static string MonthOf(DateOnly month) => month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private static string Text(int year) => year.ToString(CultureInfo.InvariantCulture);
}

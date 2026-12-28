using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// A line in a month's table: what it plans and has, how it stands year to date and how it is judged.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="CategoryId">The lowest-level category the line is in.</param>
/// <param name="Direction">Whether the line is income or an expense.</param>
/// <param name="LineType">The line's type, which decides how it is judged.</param>
/// <param name="Planned">What the line plans for the month.</param>
/// <param name="Actual">The line's actual for the month: what is recorded, or the plan standing in, or
/// <see langword="null"/> when an unsorted split on its category turns the stand-in off.</param>
/// <param name="IsStandIn">Whether <paramref name="Actual"/> is the plan standing in.</param>
/// <param name="Variance">The actual less the plan, or <see langword="null"/> when there is no actual.</param>
/// <param name="YearToDatePlanned">What the line plans from January to this month.</param>
/// <param name="YearToDateActual">The line's actuals from January to this month, stand-ins counted.</param>
/// <param name="Band">The line's judgement band.</param>
/// <param name="Text">What is off, or <see langword="null"/> when there is nothing to say.</param>
/// <param name="StoredPlanned">In a preview, what the plan stores for the month when an applied proposal changes it;
/// otherwise <see langword="null"/>.</param>
/// <param name="StoredYearToDatePlanned">In a preview, what the plan stores from January to this month when an applied
/// proposal changes it; otherwise <see langword="null"/>.</param>
/// <param name="ProposalId">The proposal a new line is staged in, or <see langword="null"/> for a line of the plan.</param>
public sealed record MonthTableLine(
    LineId LineId,
    string Name,
    CategoryId CategoryId,
    LineDirection Direction,
    LineType LineType,
    decimal Planned,
    decimal? Actual,
    bool IsStandIn,
    decimal? Variance,
    decimal YearToDatePlanned,
    decimal YearToDateActual,
    VarianceBand Band,
    string? Text,
    decimal? StoredPlanned = null,
    decimal? StoredYearToDatePlanned = null,
    ProposalId? ProposalId = null);

/// <summary>
/// A category in a month's table, with its lines' totals and the unsorted payments on it. A top-level category adds up
/// its subcategories as well.
/// </summary>
/// <param name="CategoryId">The category's ID.</param>
/// <param name="Name">The category's name.</param>
/// <param name="ParentId">The top-level category it sits under, or <see langword="null"/> when it is top-level.</param>
/// <param name="Direction">Income when the category's lines plan more income than expenses, otherwise expense. Its
/// figures are in this direction: an expense category shows what is spent, not a negative.</param>
/// <param name="Planned">What the category plans for the month, net of any lines in the other direction.</param>
/// <param name="Actual">The category's actuals for the month, stand-ins counted, with its unsorted payments counted
/// by their kind.</param>
/// <param name="Variance">The actual less the plan.</param>
/// <param name="YearToDatePlanned">What the category plans from January to this month.</param>
/// <param name="YearToDateActual">The category's actuals from January to this month.</param>
/// <param name="Unsorted">What is unsorted on the category in this month, or <see langword="null"/> when nothing is.</param>
/// <param name="Band">The category's band: its total against its total plan. A category has no judgement text of its
/// own.</param>
/// <param name="Text">How much is unsorted on the category in this month, or <see langword="null"/> when none is.</param>
/// <param name="StoredPlanned">In a preview, what the plan stores for the category when an applied proposal changes
/// it, in the category's direction; otherwise <see langword="null"/>.</param>
/// <param name="StoredYearToDatePlanned">In a preview, what the plan stores for the category from January to this
/// month when an applied proposal changes it; otherwise <see langword="null"/>.</param>
/// <param name="UnsortedIncome">How much of <paramref name="Unsorted"/> is income, or <see langword="null"/> when none
/// is.</param>
public sealed record MonthTableCategory(
    CategoryId CategoryId,
    string Name,
    CategoryId? ParentId,
    LineDirection Direction,
    decimal Planned,
    decimal Actual,
    decimal Variance,
    decimal YearToDatePlanned,
    decimal YearToDateActual,
    decimal? Unsorted,
    VarianceBand Band,
    string? Text,
    decimal? StoredPlanned = null,
    decimal? StoredYearToDatePlanned = null,
    decimal? UnsortedIncome = null);

/// <summary>
/// The net of a month: income less expenses.
/// </summary>
/// <param name="Planned">What the month plans.</param>
/// <param name="Actual">The month's actuals, stand-ins counted, with unsorted payments counted by their kind.</param>
/// <param name="Variance">The actual less the plan.</param>
/// <param name="YearToDatePlanned">What is planned from January to this month.</param>
/// <param name="YearToDateActual">The actuals from January to this month.</param>
/// <param name="Band">The net's band, with higher than planned better. It is grey until the month is over.</param>
/// <param name="StoredPlanned">In a preview, what the plan stores for the month when an applied proposal changes it;
/// otherwise <see langword="null"/>.</param>
/// <param name="StoredYearToDatePlanned">In a preview, what the plan stores from January to this month when an applied
/// proposal changes it; otherwise <see langword="null"/>.</param>
public sealed record MonthTableNet(
    decimal Planned,
    decimal Actual,
    decimal Variance,
    decimal YearToDatePlanned,
    decimal YearToDateActual,
    VarianceBand Band,
    decimal? StoredPlanned = null,
    decimal? StoredYearToDatePlanned = null);

/// <summary>
/// A month of a budget year laid out as a table: every line with its judgement, every category, and the net.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="State">Whether the month is over, still open, or yet to come.</param>
/// <param name="Lines">The lines, grouped by line type (fixed, variable, provision, event) and then by name.</param>
/// <param name="Categories">The categories, each top-level one followed by its subcategories, by name.</param>
/// <param name="Net">The month's net.</param>
public sealed record MonthTable(
    int Year,
    int Month,
    BudgetMonthState State,
    IReadOnlyList<MonthTableLine> Lines,
    IReadOnlyList<MonthTableCategory> Categories,
    MonthTableNet Net)
{
    /// <summary>
    /// Lays out a month. Nothing in it is stored: the judgements depend on the current month, so they are worked out
    /// on every read.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="categories">The budget's categories.</param>
    /// <param name="lines">The budget's lines, with their planned amounts.</param>
    /// <param name="actuals">What the year's payments add up to.</param>
    /// <param name="preview">The plan with proposals switched on, or <see langword="null"/> for the stored plan. A
    /// line it changes plans its previewed amounts, the stored ones are kept beside them, and a new line a proposal
    /// stages is in the table with no actual. A frozen month keeps what is stored.</param>
    public static MonthTable Build(
        int year,
        int month,
        DateOnly currentMonth,
        IReadOnlyCollection<Category> categories,
        IReadOnlyCollection<Line> lines,
        Actuals actuals,
        PlanPreview? preview = null)
    {
        BudgetMonthState state = BudgetCalendar.StateOf(year, month, currentMonth);
        int completedMonths = state switch
        {
            BudgetMonthState.Frozen => month,
            BudgetMonthState.Current => month - 1,
            _ => 0
        };

        Dictionary<LineId, PreviewedLine> previewed = preview?.Lines.Where(l => !l.IsNew).ToDictionary(l => l.Id) ?? [];
        List<Row> rows =
        [
            .. lines.Select(line => Row.Of(line, previewed.GetValueOrDefault(line.Id), actuals, month, state, completedMonths)),
            .. preview?.Lines.Where(l => l.IsNew).Select(line => Row.OfNew(line, month)) ?? []
        ];
        List<MonthTableLine> lineRows = [.. rows.OrderBy(r => r.Line.LineType).ThenBy(r => r.Line.Name, StringComparer.OrdinalIgnoreCase).Select(r => r.ToTableLine())];

        List<MonthTableCategory> categoryRows = [];
        foreach (Category top in categories.Where(c => c.IsTopLevel).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            categoryRows.Add(CategoryRow(top, [top.Id, .. Children(categories, top)], categories, rows, actuals, month, state));
            categoryRows.AddRange(Children(categories, top)
                .Select(id => categories.Single(c => c.Id == id))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .Select(child => CategoryRow(child, [child.Id], categories, rows, actuals, month, state)));
        }

        return new MonthTable(year, month, state, lineRows, categoryRows, NetRow(categories, rows, actuals, month, state));
    }

    /// <summary>
    /// Lays out a month of a view: the view's share of each line, with the actual its members paid or received, as the
    /// view's year grid counts it. Variance, year to date, judgement, the category rows and the net are worked out as
    /// <see cref="Build"/> works them out for whole lines. A view's table shows no unsorted payments.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="categories">The budget's categories.</param>
    /// <param name="lines">The view's lines with their twelve months of plan and actual, previewed or not. A line the
    /// view's preview changes keeps its stored plan beside it, and a new line a proposal stages has no actual.</param>
    /// <param name="covered">What the year's payments add up to for the household: an unsorted split on a line's
    /// category turns its stand-in off for the judgement, as it does in the whole plan. <see langword="null"/> when no
    /// payment is unsorted.</param>
    public static MonthTable ForView(
        int year,
        int month,
        DateOnly currentMonth,
        IReadOnlyCollection<Category> categories,
        IReadOnlyCollection<ViewLine> lines,
        Actuals? covered = null)
    {
        covered ??= Actuals.None;
        BudgetMonthState state = BudgetCalendar.StateOf(year, month, currentMonth);
        int completedMonths = state switch
        {
            BudgetMonthState.Frozen => month,
            BudgetMonthState.Current => month - 1,
            _ => 0
        };

        List<Row> rows = [.. lines.Select(line => Row.OfView(line, covered, month, state, completedMonths))];
        List<MonthTableLine> lineRows = [.. rows.OrderBy(r => r.Line.LineType).ThenBy(r => r.Line.Name, StringComparer.OrdinalIgnoreCase).Select(r => r.ToTableLine())];

        List<MonthTableCategory> categoryRows = [];
        foreach (Category top in categories.Where(c => c.IsTopLevel).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            categoryRows.Add(CategoryRow(top, [top.Id, .. Children(categories, top)], categories, rows, Actuals.None, month, state));
            categoryRows.AddRange(Children(categories, top)
                .Select(id => categories.Single(c => c.Id == id))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .Select(child => CategoryRow(child, [child.Id], categories, rows, Actuals.None, month, state)));
        }

        return new MonthTable(year, month, state, lineRows, categoryRows, NetRow(categories, rows, Actuals.None, month, state));
    }

    private static IEnumerable<CategoryId> Children(IReadOnlyCollection<Category> categories, Category top) =>
        categories.Where(c => c.ParentId == top.Id).Select(c => c.Id);

    private static MonthTableCategory CategoryRow(
        Category category,
        IReadOnlyList<CategoryId> scope,
        IReadOnlyCollection<Category> categories,
        List<Row> rows,
        Actuals actuals,
        int month,
        BudgetMonthState state)
    {
        List<Row> inScope = [.. rows.Where(r => scope.Contains(r.Line.CategoryId))];
        decimal? unsorted = SumUnsorted(scope, actuals, month);
        decimal unsortedIncome = scope.Sum(id => actuals.UnsortedIncomeFor(id, month));
        Totals totals = Totals.Of(inScope, scope, actuals, month);

        LineDirection direction = totals.Planned > 0 ? LineDirection.Income : LineDirection.Expense;
        decimal flip = direction == LineDirection.Income ? 1m : -1m;
        decimal planned = totals.Planned * flip;
        decimal actual = totals.Actual * flip;
        bool anythingRecorded = unsorted is not null || inScope.Any(r => r.Recorded);

        VarianceBand band = BandOf(state, anythingRecorded, direction, planned, actual);
        string? text = unsorted is { } amount && amount != 0 ? $"{FixedAndEventJudge.FormatRand(Math.Abs(amount))} unsorted" : null;
        decimal storedPlanned = totals.StoredPlanned * flip;
        decimal storedYearToDatePlanned = totals.StoredYearToDatePlanned * flip;

        return new MonthTableCategory(
            category.Id,
            category.Name,
            category.ParentId,
            direction,
            planned,
            actual,
            actual - planned,
            totals.YearToDatePlanned * flip,
            totals.YearToDateActual * flip,
            unsorted,
            band,
            text,
            storedPlanned != planned ? storedPlanned : null,
            storedYearToDatePlanned != totals.YearToDatePlanned * flip ? storedYearToDatePlanned : null,
            unsortedIncome != 0m ? unsortedIncome : null);
    }

    private static MonthTableNet NetRow(
        IReadOnlyCollection<Category> categories,
        List<Row> rows,
        Actuals actuals,
        int month,
        BudgetMonthState state)
    {
        List<CategoryId> everyCategory = [.. categories.Select(c => c.Id)];
        Totals totals = Totals.Of(rows, everyCategory, actuals, month);
        bool anythingRecorded = rows.Any(r => r.Recorded)
            || SumUnsorted(everyCategory, actuals, month) is not null;

        // The net is judged on a month that is over, and stays grey while it is open
        VarianceBand band = state == BudgetMonthState.Frozen && anythingRecorded
            ? VarianceBands.Judge(LineDirection.Income, totals.Planned, totals.Actual)
            : VarianceBand.NotKnown;

        return new MonthTableNet(
            totals.Planned,
            totals.Actual,
            totals.Actual - totals.Planned,
            totals.YearToDatePlanned,
            totals.YearToDateActual,
            band,
            totals.StoredPlanned != totals.Planned ? totals.StoredPlanned : null,
            totals.StoredYearToDatePlanned != totals.YearToDatePlanned ? totals.StoredYearToDatePlanned : null);
    }

    private static VarianceBand BandOf(
        BudgetMonthState state,
        bool anythingRecorded,
        LineDirection direction,
        decimal planned,
        decimal actual) => state switch
        {
            BudgetMonthState.Frozen when anythingRecorded => VarianceBands.Judge(direction, planned, actual),
            BudgetMonthState.Current when anythingRecorded => VarianceBands.JudgeCurrentMonth(direction, planned, actual),
            _ => VarianceBand.NotKnown
        };

    private static decimal? SumUnsorted(IEnumerable<CategoryId> scope, Actuals actuals, int month)
    {
        decimal?[] amounts = [.. scope.Select(category => actuals.UnsortedFor(category, month)).Where(amount => amount is not null)];
        return amounts.Length > 0 ? amounts.Sum() : null;
    }

    // The facts of a line a row needs, from a line of the plan or from a new line a proposal stages
    private sealed record LineFacts(LineId Id, string Name, CategoryId CategoryId, LineDirection Direction, LineType LineType);

    // One line's figures for the month, worked out once and shared by its row and by the totals above it
    private sealed record Row(
        LineFacts Line,
        decimal Planned,
        decimal StoredPlanned,
        LineActual? Actual,
        decimal YearToDatePlanned,
        decimal StoredYearToDatePlanned,
        decimal YearToDateActual,
        LineJudgement Judgement,
        bool Recorded,
        ProposalId? ProposalId = null)
    {
        public static Row Of(Line stored, PreviewedLine? previewed, Actuals actuals, int month, BudgetMonthState state, int completedMonths)
        {
            LineFacts line = new(stored.Id, stored.Name, stored.CategoryId, stored.Direction, stored.LineType);
            decimal[] storedPlanned = new decimal[PlanCalculator.MonthsInYear];
            foreach (PlannedAmount amount in stored.PlannedAmounts)
            {
                storedPlanned[amount.Month - 1] = amount.Amount.Amount;
            }

            // A previewed line plans its previewed amounts; the stored ones are kept to show beside them
            decimal[] planned = previewed is null ? storedPlanned : AmountsOf(previewed, storedPlanned);

            // Months after this one are left out, so a provision is judged on what it has used by this month
            decimal?[] recorded =
            [
                .. Enumerable.Range(1, PlanCalculator.MonthsInYear)
                    .Select(m => m <= month ? actuals.ForLine(line.Id, m) : null)
            ];
            LineActual? actual = actuals.ActualFor(line.Id, line.CategoryId, month, planned[month - 1]);
            decimal yearToDateActual = Enumerable.Range(1, month)
                .Sum(m => actuals.ActualFor(line.Id, line.CategoryId, m, planned[m - 1])?.Amount ?? 0m);

            // A line is covered by an unsorted split when its category has one by this month
            bool isUnsorted = Enumerable.Range(1, month).Any(m => actuals.UnsortedFor(line.CategoryId, m) is not null);

            LineJudgement judgement = Judged(line, planned, recorded, month, state, completedMonths, isUnsorted);

            return new Row(
                line,
                planned[month - 1],
                storedPlanned[month - 1],
                actual,
                planned.Take(month).Sum(),
                storedPlanned.Take(month).Sum(),
                yearToDateActual,
                judgement,
                actuals.ForLine(line.Id, month) is not null);
        }

        // A line of a view: its share is the plan, and the actuals are what the view's members paid or received
        public static Row OfView(ViewLine line, Actuals covered, int month, BudgetMonthState state, int completedMonths)
        {
            LineFacts facts = new(line.LineId, line.Name, line.CategoryId, line.Direction, line.LineType);
            decimal[] planned = [.. line.Planned];
            decimal[] stored = [.. line.StoredPlanned ?? line.Planned];
            bool isNew = line.ProposalId is not null;
            LineActual? actual = line.Actual[month - 1] is { } amount ? new LineActual(amount, line.StandIn[month - 1]) : null;
            decimal yearToDateActual = Enumerable.Range(1, month).Sum(m => line.Actual[m - 1] ?? 0m);

            // A stand-in is not recorded: only what its members paid or received is
            decimal?[] recorded =
            [
                .. Enumerable.Range(1, PlanCalculator.MonthsInYear)
                    .Select(m => m <= month && !line.StandIn[m - 1] ? line.Actual[m - 1] : null)
            ];
            bool isUnsorted = Enumerable.Range(1, month).Any(m => covered.UnsortedFor(line.CategoryId, m) is not null);

            return new Row(
                facts,
                planned[month - 1],
                isNew ? 0m : stored[month - 1],
                actual,
                planned.Take(month).Sum(),
                isNew ? 0m : stored.Take(month).Sum(),
                yearToDateActual,
                isNew ? LineJudgement.NotKnown : Judged(facts, planned, recorded, month, state, completedMonths, isUnsorted),
                recorded[month - 1] is not null,
                line.ProposalId);
        }

        // How a line stands: judged on the months that are over, and on what is certain in the current month
        private static LineJudgement Judged(
            LineFacts line,
            decimal[] planned,
            decimal?[] recorded,
            int month,
            BudgetMonthState state,
            int completedMonths,
            bool isUnsorted)
        {
            LineJudgement judgement = state == BudgetMonthState.Ahead
                ? LineJudgement.NotKnown
                : JudgeLine(line, planned, recorded, completedMonths, isUnsorted);
            if (state == BudgetMonthState.Current && !isUnsorted && line.LineType != LineType.Provision)
            {
                judgement = WithThisMonth(judgement, line.Direction, planned[month - 1], recorded[month - 1]);
            }

            return judgement;
        }

        // A new line a proposal stages has nothing stored, no actual and nothing to judge
        public static Row OfNew(PreviewedLine line, int month)
        {
            decimal[] planned = AmountsOf(line, new decimal[PlanCalculator.MonthsInYear]);

            return new Row(
                new LineFacts(line.Id, line.Name, line.CategoryId, line.Direction, line.LineType),
                planned[month - 1],
                0m,
                null,
                planned.Take(month).Sum(),
                0m,
                0m,
                LineJudgement.NotKnown,
                false,
                line.ProposalId);
        }

        private static decimal[] AmountsOf(PreviewedLine line, decimal[] fallback)
        {
            decimal[] amounts = [.. fallback];
            foreach (PreviewedMonth previewedMonth in line.Months)
            {
                amounts[previewedMonth.Month - 1] = previewedMonth.Amount.Amount;
            }

            return amounts;
        }

        public MonthTableLine ToTableLine() => new(
            Line.Id,
            Line.Name,
            Line.CategoryId,
            Line.Direction,
            Line.LineType,
            Planned,
            Actual?.Amount,
            Actual?.IsStandIn ?? false,
            Actual is { } actual ? actual.Amount - Planned : null,
            YearToDatePlanned,
            YearToDateActual,
            Judgement.Band,
            Judgement.Text,
            ProposalId is null && StoredPlanned != Planned ? StoredPlanned : null,
            ProposalId is null && StoredYearToDatePlanned != YearToDatePlanned ? StoredYearToDatePlanned : null,
            ProposalId);

        private static LineJudgement JudgeLine(
            LineFacts line,
            decimal[] planned,
            decimal?[] recorded,
            int completedMonths,
            bool isUnsorted) => line.LineType switch
            {
                LineType.Fixed or LineType.Event => FixedAndEventJudge.Judge(line.LineType, line.Direction, planned, recorded, completedMonths, isUnsorted),
                LineType.Variable => VariableAndProvisionJudge.JudgeVariable(line.Direction, planned, recorded, completedMonths, isUnsorted),
                _ => VariableAndProvisionJudge.JudgeProvision(line.Direction, planned, recorded, completedMonths, isUnsorted)
            };

        // The current month shows only what is certain: an expense already over its plan
        private static LineJudgement WithThisMonth(LineJudgement judgement, LineDirection direction, decimal planned, decimal? recorded)
        {
            if (direction != LineDirection.Expense || recorded is not { } actual)
            {
                return judgement;
            }

            VarianceBand thisMonth = VarianceBands.JudgeCurrentMonth(direction, planned, actual);
            if (thisMonth.IsFine)
            {
                return judgement;
            }

            string over = $"{FixedAndEventJudge.FormatRand(actual - planned)} over this month";
            return new LineJudgement(
                thisMonth.IsWorseThan(judgement.Band) ? thisMonth : judgement.Band,
                judgement.Text is null ? over : $"{judgement.Text}; {over}");
        }
    }

    // Income less expenses over some rows, with the unsorted payments on their categories counted by their kind
    private readonly record struct Totals(
        decimal Planned,
        decimal Actual,
        decimal YearToDatePlanned,
        decimal YearToDateActual,
        decimal StoredPlanned,
        decimal StoredYearToDatePlanned)
    {
        public static Totals Of(List<Row> rows, IReadOnlyList<CategoryId> scope, Actuals actuals, int month)
        {
            static decimal Sign(Row row) => row.Line.Direction == LineDirection.Income ? 1m : -1m;

            decimal Unsorted(int m) => scope.Sum(id => actuals.UnsortedIncomeFor(id, m) - actuals.UnsortedExpensesFor(id, m));

            return new Totals(
                rows.Sum(r => Sign(r) * r.Planned),
                rows.Sum(r => Sign(r) * (r.Actual?.Amount ?? 0m)) + Unsorted(month),
                rows.Sum(r => Sign(r) * r.YearToDatePlanned),
                rows.Sum(r => Sign(r) * r.YearToDateActual) + Enumerable.Range(1, month).Sum(Unsorted),
                rows.Sum(r => Sign(r) * r.StoredPlanned),
                rows.Sum(r => Sign(r) * r.StoredYearToDatePlanned));
        }
    }
}

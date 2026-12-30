using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// A line in a view, with what it plans and what its actual is in each month.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="CategoryId">The lowest-level category the line is in.</param>
/// <param name="Direction">Whether the line is income or an expense.</param>
/// <param name="LineType">The line's type, which decides how it is judged.</param>
/// <param name="Planned">What the view's share of the line plans in each month, January first.</param>
/// <param name="Actual">The view's share of the line's actual in each month: what its members made or received, or the
/// plan standing in; <see langword="null"/> where an unsorted split turns the stand-in off.</param>
/// <param name="StandIn">Whether each month's actual is the plan standing in, January first.</param>
/// <param name="StoredPlanned">In a preview, what the view's share of the line plans in each month in the stored plan,
/// when the preview changes it; otherwise <see langword="null"/>.</param>
/// <param name="ProposalId">The proposal a new line is staged in, or <see langword="null"/> for a line of the plan.</param>
public sealed record ViewLine(
    LineId LineId,
    string Name,
    CategoryId CategoryId,
    LineDirection Direction,
    LineType LineType,
    IReadOnlyList<decimal> Planned,
    IReadOnlyList<decimal?> Actual,
    IReadOnlyList<bool> StandIn,
    IReadOnlyList<decimal>? StoredPlanned = null,
    ProposalId? ProposalId = null);

/// <summary>
/// A payslip line in a view.
/// </summary>
/// <param name="Line">The line's figures. A payslip line's plan stands in as its actual, except net pay, which is
/// recorded like any line.</param>
/// <param name="Kind">The line's payslip kind, or <see langword="null"/> for net pay, which has none.</param>
/// <param name="IsNetPay">Whether this is the payslip's net pay line.</param>
/// <param name="IsTaxed">Whether a company contribution is taxed.</param>
public sealed record ViewPayslipLine(ViewLine Line, PayslipKind? Kind, bool IsNetPay, bool IsTaxed = true);

/// <summary>
/// A payslip in a view.
/// </summary>
/// <param name="PayslipId">The payslip's ID.</param>
/// <param name="OwnerId">The member it belongs to.</param>
/// <param name="Name">Its name.</param>
/// <param name="Lines">Its lines, net pay among them.</param>
/// <param name="TaxableIncome">Its taxable income in each month, January first.</param>
/// <param name="NetPay">What its net pay plans in each month, January first.</param>
/// <param name="StoredNetPay">In a preview, what its net pay plans in the stored plan, when the preview changes it;
/// otherwise <see langword="null"/>.</param>
public sealed record ViewPayslip(
    PayslipId PayslipId,
    UserId OwnerId,
    string Name,
    IReadOnlyList<ViewPayslipLine> Lines,
    IReadOnlyList<decimal> TaxableIncome,
    IReadOnlyList<decimal> NetPay,
    IReadOnlyList<decimal>? StoredNetPay = null);

/// <summary>
/// A view's totals in each month: income is net pay and other income, never a payslip's gross, and expenses count what
/// is unsorted.
/// </summary>
/// <param name="IncomePlanned">The income planned in each month.</param>
/// <param name="IncomeActual">The income's actual in each month.</param>
/// <param name="ExpensesPlanned">The expenses planned in each month.</param>
/// <param name="ExpensesActual">The expenses' actual in each month, unsorted payments counted.</param>
/// <param name="NetPlanned">Income less expenses planned in each month.</param>
/// <param name="NetActual">Income less expenses' actual in each month.</param>
/// <param name="StoredIncomePlanned">In a preview, the income the stored plan has, when the preview changes it;
/// otherwise <see langword="null"/>.</param>
/// <param name="StoredExpensesPlanned">In a preview, the expenses the stored plan has, when the preview changes them;
/// otherwise <see langword="null"/>.</param>
/// <param name="StoredNetPlanned">In a preview, the net the stored plan has, when the preview changes it; otherwise
/// <see langword="null"/>.</param>
public sealed record ViewTotals(
    IReadOnlyList<decimal> IncomePlanned,
    IReadOnlyList<decimal> IncomeActual,
    IReadOnlyList<decimal> ExpensesPlanned,
    IReadOnlyList<decimal> ExpensesActual,
    IReadOnlyList<decimal> NetPlanned,
    IReadOnlyList<decimal> NetActual,
    IReadOnlyList<decimal>? StoredIncomePlanned = null,
    IReadOnlyList<decimal>? StoredExpensesPlanned = null,
    IReadOnlyList<decimal>? StoredNetPlanned = null);

/// <summary>
/// What is unsorted on a category in a view: the splits its members paid or received on the category itself.
/// </summary>
/// <param name="CategoryId">The lowest-level category the splits are on.</param>
/// <param name="Income">The unsorted income in each month, January first, in rand; <see langword="null"/> in a month
/// with none.</param>
/// <param name="Expenses">The unsorted expenses less refunds in each month, January first, in rand;
/// <see langword="null"/> in a month with none.</param>
public sealed record ViewUnsorted(CategoryId CategoryId, IReadOnlyList<decimal?> Income, IReadOnlyList<decimal?> Expenses);

/// <summary>
/// A member's personal view of a budget year, or the household's, which is the sum of the members'.
/// </summary>
/// <param name="MemberId">The member whose view this is, or <see langword="null"/> for the household's.</param>
/// <param name="Payslips">The payslips in the view.</param>
/// <param name="Lines">The other lines in the view: income not on a payslip, then expenses.</param>
/// <param name="Totals">The view's totals and net, which count what is unsorted.</param>
/// <param name="Unsorted">What is unsorted on each category that has any.</param>
public sealed record BudgetView(
    UserId? MemberId,
    IReadOnlyList<ViewPayslip> Payslips,
    IReadOnlyList<ViewLine> Lines,
    ViewTotals Totals,
    IReadOnlyList<ViewUnsorted> Unsorted)
{
    private const int Months = PlanCalculator.MonthsInYear;

    /// <summary>
    /// Gets the lines a month's table is laid out from: the net pay of the payslips in the view, then the other lines. A
    /// payslip's other lines are shown under its net pay, not counted.
    /// </summary>
    public IReadOnlyList<ViewLine> TableLines =>
    [
        .. Payslips.SelectMany(payslip => payslip.Lines.Where(line => line.IsNetPay).Select(line => line.Line)),
        .. Lines
    ];

    /// <summary>
    /// Works out a member's personal view: their payslips, their share of the other lines by who pays from each month,
    /// and actuals by who made or received each payment. A stand-in is shared by the payer split.
    /// </summary>
    /// <param name="budget">The budget, with its lines and payslips.</param>
    /// <param name="member">The member.</param>
    /// <param name="actuals">What the year's payments add up to.</param>
    /// <param name="preview">A preview whose planned amounts, who-pays splits and new lines stand in for the stored
    /// ones, or <see langword="null"/> for the stored plan. What a preview changes keeps the stored figure beside it.
    /// Actuals never change with a preview, except that a stand-in follows the previewed plan and split; a new line has
    /// no actual.</param>
    public static BudgetView Personal(
        Budget.Entities.Budget budget,
        UserId member,
        MemberActuals actuals,
        PlanPreview? preview = null)
    {
        Actuals own = actuals.For(member);
        List<ViewPayslip> payslips = [];
        foreach (Payslip payslip in budget.Payslips.Where(p => p.OwnerId == member).OrderBy(p => p.Name))
        {
            payslips.Add(PayslipView(budget, payslip, actuals.Household, own, preview));
        }

        HashSet<LineId> netPayLines = [.. budget.Payslips.Select(p => p.NetPayLineId)];
        List<(Line? Line, PreviewedLine? Previewed)> candidates =
        [
            .. budget.Lines
                .Where(l => l.PayslipId is null && !netPayLines.Contains(l.Id))
                .Select(l => ((Line?)l, preview?.Lines.FirstOrDefault(p => p.Id == l.Id && !p.IsNew))),
            .. (preview?.Lines.Where(l => l.IsNew) ?? []).Select(l => ((Line?)null, (PreviewedLine?)l))
        ];

        List<ViewLine> lines = [];
        foreach ((Line? line, PreviewedLine? previewed) in candidates
            .OrderBy(c => c.Line?.Direction ?? c.Previewed!.Direction)
            .ThenBy(c => c.Line?.Name ?? c.Previewed!.Name))
        {
            LineId id = line?.Id ?? previewed!.Id;
            decimal[] stored = line is null ? new decimal[Months] : PlannedMonths(line);
            decimal[] planned = previewed is null ? stored : [.. previewed.Months.Select(m => m.Amount.Amount)];
            decimal[] storedShare = line is null
                ? new decimal[Months]
                : [.. Enumerable.Range(1, Months).Select(m => ShareOf(line.PayersFor(m, budget.TriggerMonths), member))];
            decimal[] share = previewed is { Payers.Count: > 0 }
                ? [.. Enumerable.Range(1, Months).Select(m => ShareOf(previewed.Payers[m - 1].Payers, member))]
                : storedShare;
            if (share.All(s => s == 0m) && storedShare.All(s => s == 0m) && !Enumerable.Range(1, Months).Any(m => own.ForLine(id, m) is not null))
            {
                continue;
            }

            decimal[] now = [.. planned.Select((amount, i) => amount * share[i])];
            decimal[] was = [.. stored.Select((amount, i) => amount * storedShare[i])];
            lines.Add(new ViewLine(
                id,
                line?.Name ?? previewed!.Name,
                line?.CategoryId ?? previewed!.CategoryId,
                line?.Direction ?? previewed!.Direction,
                line?.LineType ?? previewed!.LineType,
                now,
                previewed is { IsNew: true }
                    ? new decimal?[Months]
                    : [.. Enumerable.Range(1, Months).Select(m => ActualOf(id, line!.CategoryId, m, planned[m - 1], share[m - 1], actuals.Household, own))],
                previewed is { IsNew: true }
                    ? new bool[Months]
                    : [.. Enumerable.Range(1, Months).Select(m => IsStandIn(id, line!.CategoryId, m, planned[m - 1], actuals.Household))],
                Differing(now, was),
                previewed?.ProposalId));
        }

        return new BudgetView(member, payslips, lines, TotalsOf(payslips, lines, own), UnsortedOf(own));
    }

    /// <summary>
    /// Works out the household's view: the sum of every member's personal view, so income counts net pay and other
    /// income, not gross.
    /// </summary>
    /// <param name="views">The members' personal views.</param>
    public static BudgetView Household(IReadOnlyCollection<BudgetView> views)
    {
        List<ViewLine> lines = [.. views
            .SelectMany(view => view.Lines)
            .GroupBy(line => line.LineId)
            .Select(group => new ViewLine(
                group.Key,
                group.First().Name,
                group.First().CategoryId,
                group.First().Direction,
                group.First().LineType,
                SumMonths(group.Select(line => line.Planned)),
                SumActuals(group.Select(line => line.Actual)),
                [.. Enumerable.Range(0, Months).Select(i => group.All(line => line.StandIn[i]))],
                Differing(SumMonths(group.Select(line => line.Planned)), SumMonths(group.Select(line => line.StoredPlanned ?? line.Planned))),
                group.Select(line => line.ProposalId).FirstOrDefault(proposal => proposal is not null)))
            .OrderBy(line => line.Direction)
            .ThenBy(line => line.Name)];

        return new BudgetView(
            null,
            [.. views.SelectMany(view => view.Payslips).OrderBy(payslip => payslip.Name)],
            lines,
            new ViewTotals(
                SumMonths(views.Select(view => view.Totals.IncomePlanned)),
                SumMonths(views.Select(view => view.Totals.IncomeActual)),
                SumMonths(views.Select(view => view.Totals.ExpensesPlanned)),
                SumMonths(views.Select(view => view.Totals.ExpensesActual)),
                SumMonths(views.Select(view => view.Totals.NetPlanned)),
                SumMonths(views.Select(view => view.Totals.NetActual)),
                Differing(SumMonths(views.Select(view => view.Totals.IncomePlanned)), SumMonths(views.Select(view => view.Totals.StoredIncomePlanned ?? view.Totals.IncomePlanned))),
                Differing(SumMonths(views.Select(view => view.Totals.ExpensesPlanned)), SumMonths(views.Select(view => view.Totals.StoredExpensesPlanned ?? view.Totals.ExpensesPlanned))),
                Differing(SumMonths(views.Select(view => view.Totals.NetPlanned)), SumMonths(views.Select(view => view.Totals.StoredNetPlanned ?? view.Totals.NetPlanned)))),
            [.. views
                .SelectMany(view => view.Unsorted)
                .GroupBy(unsorted => unsorted.CategoryId)
                .Select(group => new ViewUnsorted(
                    group.Key,
                    SumActuals(group.Select(unsorted => unsorted.Income)),
                    SumActuals(group.Select(unsorted => unsorted.Expenses))))]);
    }

    private static ViewPayslip PayslipView(Budget.Entities.Budget budget, Payslip payslip, Actuals household, Actuals own, PlanPreview? preview)
    {
        List<ViewPayslipLine> lines = [];
        foreach (Line line in budget.Lines.Where(l => l.PayslipId == payslip.Id || l.Id == payslip.NetPayLineId).OrderBy(l => l.Id == payslip.NetPayLineId).ThenBy(l => l.PayslipKind).ThenBy(l => l.Name))
        {
            bool isNetPay = line.Id == payslip.NetPayLineId;
            decimal[] planned = PlannedMonths(line, preview);
            IReadOnlyList<decimal>? stored = Differing(planned, PlannedMonths(line));

            // Only net pay takes payments: every other payslip line's plan stands in as its actual
            decimal?[] actual = isNetPay
                ? [.. Enumerable.Range(1, Months).Select(m => ActualOf(line.Id, line.CategoryId, m, planned[m - 1], 1m, household, own))]
                : [.. planned.Select(amount => (decimal?)amount)];
            bool[] standIn = isNetPay
                ? [.. Enumerable.Range(1, Months).Select(m => IsStandIn(line.Id, line.CategoryId, m, planned[m - 1], household))]
                : [.. Enumerable.Repeat(true, Months)];
            lines.Add(new ViewPayslipLine(
                new ViewLine(line.Id, line.Name, line.CategoryId, line.Direction, line.LineType, planned, actual, standIn, stored),
                line.PayslipKind,
                isNetPay,
                line.IsTaxed));
        }

        decimal[] taxable =
        [
            .. Enumerable.Range(0, Months).Select(i => PayslipCalculator.TaxableIncome(
                lines.Where(l => l.Kind is not null)
                    .Select(l => new PayslipAmount(l.Kind!.Value, Money.Create(l.Line.Planned[i], PlanCalculator.Currency).Value, l.IsTaxed))).Amount)
        ];

        return new ViewPayslip(
            payslip.Id,
            payslip.OwnerId,
            payslip.Name,
            lines,
            taxable,
            lines.Single(l => l.IsNetPay).Line.Planned,
            lines.Single(l => l.IsNetPay).Line.StoredPlanned);
    }

    private static IReadOnlyList<ViewUnsorted> UnsortedOf(Actuals own) =>
    [
        .. own.UnsortedCategories.Select(category => new ViewUnsorted(
            category,
            [.. Enumerable.Range(1, Months).Select(m => OrNone(own.UnsortedIncomeFor(category, m)))],
            [.. Enumerable.Range(1, Months).Select(m => OrNone(own.UnsortedExpensesFor(category, m)))]))
    ];

    private static decimal? OrNone(decimal amount) => amount == 0m ? null : amount;

    private static ViewTotals TotalsOf(List<ViewPayslip> payslips, List<ViewLine> lines, Actuals own)
    {
        // Income is net pay and other income; a payslip's gross lines are never counted
        List<ViewLine> income =
        [
            .. payslips.SelectMany(payslip => payslip.Lines).Where(l => l.IsNetPay).Select(l => l.Line),
            .. lines.Where(l => l.Direction == LineDirection.Income)
        ];
        List<ViewLine> expenses = [.. lines.Where(l => l.Direction == LineDirection.Expense)];

        decimal[] incomePlanned = SumMonths(income.Select(l => l.Planned));
        decimal[] incomeActual = SumActuals(income.Select(l => l.Actual))
            .Select((amount, i) => (amount ?? 0m) + own.UnsortedIncomeTotal(i + 1))
            .ToArray();
        decimal[] expensesPlanned = SumMonths(expenses.Select(l => l.Planned));
        decimal[] expensesActual = SumActuals(expenses.Select(l => l.Actual))
            .Select((amount, i) => (amount ?? 0m) + own.UnsortedExpensesTotal(i + 1))
            .ToArray();

        decimal[] storedIncome = SumMonths(income.Select(l => l.StoredPlanned ?? l.Planned));
        decimal[] storedExpenses = SumMonths(expenses.Select(l => l.StoredPlanned ?? l.Planned));
        decimal[] netPlanned = [.. incomePlanned.Select((amount, i) => amount - expensesPlanned[i])];

        return new ViewTotals(
            incomePlanned,
            incomeActual,
            expensesPlanned,
            expensesActual,
            netPlanned,
            [.. incomeActual.Select((amount, i) => amount - expensesActual[i])],
            Differing(incomePlanned, storedIncome),
            Differing(expensesPlanned, storedExpenses),
            Differing(netPlanned, [.. storedIncome.Select((amount, i) => amount - storedExpenses[i])]));
    }

    private static decimal[] PlannedMonths(Line line, PlanPreview? preview = null)
    {
        decimal[] planned = new decimal[Months];
        foreach (PlannedAmount amount in line.PlannedAmounts)
        {
            planned[amount.Month - 1] = amount.Amount.Amount;
        }

        if (preview?.Lines.FirstOrDefault(l => l.Id == line.Id && !l.IsNew) is { } previewed)
        {
            foreach (PreviewedMonth month in previewed.Months)
            {
                planned[month.Month - 1] = month.Amount.Amount;
            }
        }

        return planned;
    }

    // A member's share of a line, from 0 to 1, when these members pay it
    private static decimal ShareOf(IReadOnlyList<Payer> payers, UserId member) =>
        payers.Where(payer => payer.UserId == member).Sum(payer => payer.Percent) / 100m;

    // The figures a preview replaces, or null when it changes none of them
    private static IReadOnlyList<decimal>? Differing(decimal[] now, decimal[] stored) => now.SequenceEqual(stored) ? null : stored;

    private static decimal? ActualOf(LineId line, CategoryId category, int month, decimal planned, decimal share, Actuals household, Actuals own)
    {
        LineActual? actual = household.ActualFor(line, category, month, planned);
        if (actual is null)
        {
            return null;
        }

        return actual.Value.IsStandIn ? planned * share : own.ForLine(line, month) ?? 0m;
    }

    // Whether the plan stands in for the line's actual in a month: nothing is recorded and no unsorted split turns it off
    private static bool IsStandIn(LineId line, CategoryId category, int month, decimal planned, Actuals household) =>
        household.ActualFor(line, category, month, planned) is { IsStandIn: true };

    private static decimal[] SumMonths(IEnumerable<IReadOnlyList<decimal>> months)
    {
        decimal[] sum = new decimal[Months];
        foreach (IReadOnlyList<decimal> row in months)
        {
            for (int i = 0; i < Months; i++)
            {
                sum[i] += row[i];
            }
        }

        return sum;
    }

    private static decimal?[] SumActuals(IEnumerable<IReadOnlyList<decimal?>> months)
    {
        decimal?[] sum = new decimal?[Months];
        foreach (IReadOnlyList<decimal?> row in months)
        {
            for (int i = 0; i < Months; i++)
            {
                if (row[i] is { } amount)
                {
                    sum[i] = (sum[i] ?? 0m) + amount;
                }
            }
        }

        return sum;
    }
}

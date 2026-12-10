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
/// <param name="Planned">What the view's share of the line plans in each month, January first.</param>
/// <param name="Actual">The view's share of the line's actual in each month: what its members made or received, or the
/// plan standing in; <see langword="null"/> where an unsorted split turns the stand-in off.</param>
public sealed record ViewLine(
    LineId LineId,
    string Name,
    CategoryId CategoryId,
    LineDirection Direction,
    IReadOnlyList<decimal> Planned,
    IReadOnlyList<decimal?> Actual);

/// <summary>
/// A payslip line in a view.
/// </summary>
/// <param name="Line">The line's figures. A payslip line's plan stands in as its actual, except net pay, which is
/// recorded like any line.</param>
/// <param name="Kind">The line's payslip kind, or <see langword="null"/> for net pay, which has none.</param>
/// <param name="IsNetPay">Whether this is the payslip's net pay line.</param>
public sealed record ViewPayslipLine(ViewLine Line, PayslipKind? Kind, bool IsNetPay);

/// <summary>
/// A payslip in a view.
/// </summary>
/// <param name="PayslipId">The payslip's ID.</param>
/// <param name="OwnerId">The member it belongs to.</param>
/// <param name="Name">Its name.</param>
/// <param name="Lines">Its lines, net pay among them.</param>
/// <param name="TaxableIncome">Its taxable income in each month, January first.</param>
/// <param name="NetPay">What its net pay plans in each month, January first.</param>
public sealed record ViewPayslip(
    PayslipId PayslipId,
    UserId OwnerId,
    string Name,
    IReadOnlyList<ViewPayslipLine> Lines,
    IReadOnlyList<decimal> TaxableIncome,
    IReadOnlyList<decimal> NetPay);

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
public sealed record ViewTotals(
    IReadOnlyList<decimal> IncomePlanned,
    IReadOnlyList<decimal> IncomeActual,
    IReadOnlyList<decimal> ExpensesPlanned,
    IReadOnlyList<decimal> ExpensesActual,
    IReadOnlyList<decimal> NetPlanned,
    IReadOnlyList<decimal> NetActual);

/// <summary>
/// A member's personal view of a budget year, or the household's, which is the sum of the members'.
/// </summary>
/// <param name="MemberId">The member whose view this is, or <see langword="null"/> for the household's.</param>
/// <param name="Payslips">The payslips in the view.</param>
/// <param name="Lines">The other lines in the view: income not on a payslip, then expenses.</param>
/// <param name="Totals">The view's totals and net.</param>
public sealed record BudgetView(
    UserId? MemberId,
    IReadOnlyList<ViewPayslip> Payslips,
    IReadOnlyList<ViewLine> Lines,
    ViewTotals Totals)
{
    private const int Months = PlanCalculator.MonthsInYear;

    /// <summary>
    /// Works out a member's personal view: their payslips, their share of the other lines by who pays from each month,
    /// and actuals by who made or received each payment. A stand-in is shared by the payer split.
    /// </summary>
    /// <param name="budget">The budget, with its lines and payslips.</param>
    /// <param name="member">The member.</param>
    /// <param name="actuals">What the year's payments add up to.</param>
    /// <param name="preview">A preview whose planned amounts stand in for the stored ones, or <see langword="null"/> for
    /// the stored plan.</param>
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
            payslips.Add(PayslipView(budget, payslip, actuals.Household, own));
        }

        HashSet<LineId> netPayLines = [.. budget.Payslips.Select(p => p.NetPayLineId)];
        List<ViewLine> lines = [];
        foreach (Line line in budget.Lines.Where(l => l.PayslipId is null && !netPayLines.Contains(l.Id)).OrderBy(l => l.Direction).ThenBy(l => l.Name))
        {
            decimal[] planned = PlannedMonths(line, preview);
            decimal[] share = [.. Enumerable.Range(1, Months).Select(m => ShareOf(line, member, m, budget.TriggerMonths, preview))];
            if (share.All(s => s == 0m) && !Enumerable.Range(1, Months).Any(m => own.ForLine(line.Id, m) is not null))
            {
                continue;
            }

            lines.Add(new ViewLine(
                line.Id,
                line.Name,
                line.CategoryId,
                line.Direction,
                [.. planned.Select((amount, i) => amount * share[i])],
                [.. Enumerable.Range(1, Months).Select(m => ActualOf(line, m, planned[m - 1], share[m - 1], actuals.Household, own))]));
        }

        return new BudgetView(member, payslips, lines, TotalsOf(payslips, lines, own));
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
                SumMonths(group.Select(line => line.Planned)),
                SumActuals(group.Select(line => line.Actual))))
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
                SumMonths(views.Select(view => view.Totals.NetActual))));
    }

    private static ViewPayslip PayslipView(Budget.Entities.Budget budget, Payslip payslip, Actuals household, Actuals own)
    {
        List<ViewPayslipLine> lines = [];
        foreach (Line line in budget.Lines.Where(l => l.PayslipId == payslip.Id || l.Id == payslip.NetPayLineId).OrderBy(l => l.Id == payslip.NetPayLineId).ThenBy(l => l.PayslipKind).ThenBy(l => l.Name))
        {
            bool isNetPay = line.Id == payslip.NetPayLineId;
            decimal[] planned = PlannedMonths(line);

            // Only net pay takes payments: every other payslip line's plan stands in as its actual
            decimal?[] actual = isNetPay
                ? [.. Enumerable.Range(1, Months).Select(m => ActualOf(line, m, planned[m - 1], 1m, household, own))]
                : [.. planned.Select(amount => (decimal?)amount)];
            lines.Add(new ViewPayslipLine(
                new ViewLine(line.Id, line.Name, line.CategoryId, line.Direction, planned, actual),
                line.PayslipKind,
                isNetPay));
        }

        decimal[] taxable =
        [
            .. Enumerable.Range(0, Months).Select(i => PayslipCalculator.TaxableIncome(
                lines.Where(l => l.Kind is not null)
                    .Select(l => (l.Kind!.Value, Money.Create(l.Line.Planned[i], PlanCalculator.Currency).Value))).Amount)
        ];

        return new ViewPayslip(
            payslip.Id,
            payslip.OwnerId,
            payslip.Name,
            lines,
            taxable,
            lines.Single(l => l.IsNetPay).Line.Planned);
    }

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
        decimal[] incomeActual = SumActuals(income.Select(l => l.Actual)).Select(a => a ?? 0m).ToArray();
        decimal[] expensesPlanned = SumMonths(expenses.Select(l => l.Planned));
        decimal[] expensesActual = SumActuals(expenses.Select(l => l.Actual))
            .Select((amount, i) => (amount ?? 0m) + own.UnsortedTotal(i + 1))
            .ToArray();

        return new ViewTotals(
            incomePlanned,
            incomeActual,
            expensesPlanned,
            expensesActual,
            [.. incomePlanned.Select((amount, i) => amount - expensesPlanned[i])],
            [.. incomeActual.Select((amount, i) => amount - expensesActual[i])]);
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

    // A member's share of a line in a month, from 0 to 1
    private static decimal ShareOf(Line line, UserId member, int month, IReadOnlyDictionary<TriggerId, int> triggerMonths, PlanPreview? preview = null)
    {
        PreviewedLine? previewed = preview?.Lines.FirstOrDefault(l => l.Id == line.Id && !l.IsNew);
        IReadOnlyList<Payer> payers = previewed is { Payers.Count: > 0 }
            ? previewed.Payers[month - 1].Payers
            : line.PayersFor(month, triggerMonths);

        return payers.Where(payer => payer.UserId == member).Sum(payer => payer.Percent) / 100m;
    }

    private static decimal? ActualOf(Line line, int month, decimal planned, decimal share, Actuals household, Actuals own)
    {
        LineActual? actual = household.ActualFor(line.Id, line.CategoryId, month, planned);
        if (actual is null)
        {
            return null;
        }

        return actual.Value.IsStandIn ? planned * share : own.ForLine(line.Id, month) ?? 0m;
    }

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

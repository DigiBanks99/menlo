using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What the ways to work out a payslip's pay share: its package and its hourly rate.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Stops working out a payslip's pay. Its lines keep what they plan from the current month, as typed amounts, so the
    /// plan doesn't move. The known taxes stay.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the payslip isn't in the budget or its pay isn't worked out.</returns>
    public UnitResult<BudgetError> StopPay(PayslipId payslipId, DateOnly currentMonth)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        if (payslip is null)
        {
            return new PayslipNotFoundError(payslipId);
        }

        if (payslip.Pay is not { } pay)
        {
            return new PayNotWorkedOutError(payslipId);
        }

        foreach (LineId lineId in pay.LineIds)
        {
            _lines.Single(l => l.Id == lineId).TypeOpenMonths(BudgetCalendar.FirstOpenMonth(Year, currentMonth));
        }

        payslip.ForgetPay();
        ReplanAll(pay.LineIds, currentMonth);
        if (pay is PackagePay)
        {
            AddDomainEvent(new PayslipPackageStoppedEvent(Id, payslip.Id));
        }
        else
        {
            AddDomainEvent(new PayslipHourlyPayStoppedEvent(Id, payslip.Id));
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Whether a line is worked out by its payslip's package or hourly rate.
    /// </summary>
    /// <param name="lineId">The line.</param>
    public bool FollowsPay(LineId lineId) => PayUsing(lineId) is not null;

    /// <summary>
    /// The package or the hourly rate that works out a line.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <returns>It, or <see langword="null"/> when neither works the line out.</returns>
    public WorkedOutPay? PayUsing(LineId lineId) =>
        _payslips.Find(p => p.CashLineId == lineId || p.HourlyLineId == lineId || p.Funds.Any(fund => fund.LineId == lineId))?.Pay;

    // What a payslip's pay plans for one of its lines in a month. A month before its first typed one keeps what it planned
    private static Func<int, Money> WorkedOutByPay(WorkedOutPay pay, Line line, Func<LineId, int, Money> amountOf) =>
        month => pay.AmountFor(line.Id, month, amountOf)
            ?? line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.CalculatedAmount
            ?? Money.Zero(PlanCalculator.Currency);

    // Hands over the lines that a new way to work out the pay takes and the ones it leaves, and plans them again
    private void MoveLines(WorkedOutPay? before, WorkedOutPay now, DateOnly currentMonth)
    {
        IReadOnlyList<LineId> then = before?.LineIds ?? [];
        foreach (LineId joined in now.LineIds.Except(then))
        {
            StartFollowingPay(_lines.Single(l => l.Id == joined), now, currentMonth);
        }

        List<LineId> left = [.. then.Except(now.LineIds)];
        left.ForEach(id => _lines.Single(l => l.Id == id).TypeOpenMonths(BudgetCalendar.FirstOpenMonth(Year, currentMonth)));
        TakeOutSpentRemovals();
        ReplanAll([.. now.LineIds, .. left], currentMonth);
    }

    // What the line plans before the first typed month becomes typed amounts, and nothing typed is left from then on
    private void StartFollowingPay(Line line, WorkedOutPay pay, DateOnly currentMonth)
    {
        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        line.SetPercentage(null);
        line.TypeOpenMonths(firstOpenMonth);
        line.DropTypedChangesFrom(Math.Max(firstOpenMonth, pay.FirstMonth));
        SetFollowsInflation(line, false);
    }

    private void ReplanAll(IReadOnlyCollection<LineId> changed, DateOnly currentMonth)
    {
        foreach (LineId lineId in Graph().FollowersInOrder(changed, includeRoots: true))
        {
            ReplanOne(_lines.Single(l => l.Id == lineId), currentMonth);
        }
    }

    // Why a line can't be used for the pay; nothing when it can
    private string? PayLineProblem(Payslip payslip, PayLineChoice choice, PayslipKind kind, HashSet<LineId> used)
    {
        if (choice is not ExistingPayLine existing)
        {
            return choice is NewPayLine made && !TextRule.TryTrim(made.Name, Line.MaxNameLength, out _)
                ? $"Give the new line a name of up to {Line.MaxNameLength} characters."
                : null;
        }

        if (_lines.Find(l => l.Id == existing.LineId) is not { } line || line.PayslipId != payslip.Id || line.PayslipKind != kind)
        {
            return kind == PayslipKind.Earning
                ? "Choose one of the payslip's earnings."
                : "Choose one of the payslip's company contributions.";
        }

        return line.LineType == LineType.Event ? $"{line.Name} is an event line, so Menlo can't work it out."
            : !used.Add(line.Id) ? $"{line.Name} is chosen twice. Choose another line."
            : null;
    }

    // Where the payslip's other lines sit, the category most of them share, or its net pay's when it has none
    private CategoryId PayslipLineCategory(Payslip payslip) =>
        _lines
            .Where(l => l.PayslipId == payslip.Id)
            .GroupBy(l => l.CategoryId)
            .OrderByDescending(group => group.Count())
            .Select(group => (CategoryId?)group.Key)
            .FirstOrDefault()
        ?? _lines.Single(l => l.Id == payslip.NetPayLineId).CategoryId;

    private LineId PayLine(Payslip payslip, CategoryId categoryId, PayLineChoice choice, PayslipKind kind) => choice switch
    {
        ExistingPayLine existing => existing.LineId,
        NewPayLine made => AddLine(
            new NewLine(
                categoryId,
                made.Name,
                kind == PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense,
                LineType.Fixed,
                [],
                null,
                PayslipId: payslip.Id,
                PayslipKind: kind,
                IsTaxed: made.IsTaxed),
            new HashSet<UserId>(),
            new HashSet<BeneficiaryTagId>()).Value.Id
    };
}

using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The known taxes of the budget's payslips. A payslip with one has its tax line worked out from it.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Gives a payslip the tax of a real payslip, or replaces the one it has for that month. With one, the payslip's tax
    /// line is worked out each month: the known tax, plus the top rate of what the month's taxable income differs from
    /// the known one by, never below R0. A month uses the latest known tax at or before it, and a month before the first
    /// uses the first. The first one takes the line's percentage and its typed changes away from the current month on,
    /// and stops it following inflation; amounts for a single month stay and win. The line and what follows it are recalculated from the current month to
    /// December. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="month">The month the real payslip is from: 1 to 12, or <see cref="KnownTax.DecemberBefore"/>.</param>
    /// <param name="tax">The tax on it, not below zero.</param>
    /// <param name="taxableIncome">The taxable income on it, not below zero.</param>
    /// <param name="topRate">The top rate, from 0 to 100 with up to four decimals.</param>
    /// <param name="lineId">The tax line it is for. It can be left out when the payslip has one tax line, or already
    /// has a known tax.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The known tax, or why it was refused: the payslip isn't in the budget, it has no tax line or several with
    /// none chosen, the month, an amount or the rate is wrong, the tax line is an event line, or what it would follow
    /// follows it.</returns>
    public Result<KnownTax, BudgetError> SetKnownTax(
        PayslipId payslipId,
        int month,
        Money tax,
        Money taxableIncome,
        decimal topRate,
        LineId? lineId,
        DateOnly currentMonth)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        if (payslip is null)
        {
            return new PayslipNotFoundError(payslipId);
        }

        if (!KnownTax.IsValidMonth(month))
        {
            return new InvalidKnownTaxError("The month is December of last year or a month of the budget's year.");
        }

        if (tax.Amount < 0 || taxableIncome.Amount < 0)
        {
            return new InvalidKnownTaxError("The tax and the taxable earnings can't be below zero.");
        }

        if (!tax.IsWithinStoredRange || !taxableIncome.IsWithinStoredRange)
        {
            return new InvalidKnownTaxError("An amount can be no more than R9 999 999 999 999 999.99.");
        }

        if (!Percentage.IsValidRate(topRate))
        {
            return new InvalidKnownTaxError("The top rate is from 0 to 100 with up to four decimals.");
        }

        Result<Line, BudgetError> chosen = TaxLineFor(payslip, lineId);
        if (chosen.IsFailure)
        {
            return chosen.Error;
        }

        Line line = chosen.Value;
        if (payslip.KnownTaxLineId is null)
        {
            if (line.LineType == LineType.Event)
            {
                return new EventLineCannotFollowError(line.Id);
            }

            PercentageGraph.Shape asChanged = ShapeOf(line) with { Percentage = null, FollowsTaxableIncome = true };
            if (CycleProblem(asChanged, [.. _lines.Select(l => l.Id == line.Id ? asChanged : ShapeOf(l))]) is { } cycle)
            {
                return cycle;
            }

            line.SetPercentage(null);
            line.DropTypedChangesFrom(BudgetCalendar.FirstOpenMonth(Year, currentMonth));
            SetFollowsInflation(line, false);
            TakeOutSpentRemovals();
        }

        KnownTax known = payslip.SetKnownTax(line.Id, month, tax, taxableIncome, topRate);
        Replan(line, currentMonth);
        AddDomainEvent(new PayslipKnownTaxSetEvent(Id, payslip.Id, line.Id, month));

        return known;
    }

    /// <summary>
    /// Removes a payslip's known tax from a month, and recalculates the tax line and what follows it from the current
    /// month to December. Without the last one the line keeps what it plans, as typed amounts from the current month, and
    /// takes typed amounts and a percentage again. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="month">The month it is from: 1 to 12, or <see cref="KnownTax.DecemberBefore"/>.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the payslip isn't in the budget or has no known tax from that month.</returns>
    public UnitResult<BudgetError> RemoveKnownTax(PayslipId payslipId, int month, DateOnly currentMonth)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        if (payslip is null)
        {
            return new PayslipNotFoundError(payslipId);
        }

        if (payslip.KnownTaxLineId is not { } lineId || !payslip.RemoveKnownTax(month))
        {
            return new KnownTaxNotFoundError(payslipId, month);
        }

        Line line = _lines.Single(l => l.Id == lineId);
        if (payslip.KnownTaxLineId is null)
        {
            line.TypeOpenMonths(BudgetCalendar.FirstOpenMonth(Year, currentMonth));
        }

        Replan(line, currentMonth);
        AddDomainEvent(new PayslipKnownTaxRemovedEvent(Id, payslip.Id, lineId, month));

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Whether a line is a payslip's tax line that is worked out from its last known tax.
    /// </summary>
    /// <param name="lineId">The line.</param>
    public bool FollowsKnownTax(LineId lineId) => _payslips.Exists(p => p.KnownTaxLineId == lineId);

    private Result<Line, BudgetError> TaxLineFor(Payslip payslip, LineId? lineId)
    {
        if (payslip.KnownTaxLineId is { } used)
        {
            return lineId is null || lineId == used
                ? _lines.Single(l => l.Id == used)
                : new InvalidKnownTaxError("The payslip's known taxes are for another tax line. Remove them first.");
        }

        List<Line> taxLines = [.. _lines.Where(l => l.PayslipId == payslip.Id && l.PayslipKind == PayslipKind.Tax)];
        if (taxLines.Count == 0)
        {
            return new InvalidKnownTaxError("The payslip has no tax line. Add one first.");
        }

        if (lineId is null)
        {
            return taxLines.Count == 1 ? taxLines[0] : new InvalidKnownTaxError("Choose which tax line it is for.");
        }

        return taxLines.Find(l => l.Id == lineId) is { } chosen
            ? chosen
            : new InvalidKnownTaxError("Choose one of the payslip's tax lines.");
    }
}

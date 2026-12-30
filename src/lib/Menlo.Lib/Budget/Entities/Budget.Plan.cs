using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's plan: dated changes committed to its lines, and the planned amounts worked out from them.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Commits amounts to lines from a month onwards: each becomes its line's dated change from that month, and every
    /// line committed is recalculated from the current month to December. A change replaces one that starts in the
    /// same month, and leaves earlier and later ones in place. Months before the current month are never written, and
    /// the lines' categories are marked set up unless <paramref name="markSetUp"/> is false. It is all or nothing: nothing changes when it is refused.
    /// </summary>
    /// <param name="fromMonth">The month, from 1 to 12, the amounts start in. It can't be before the current month.</param>
    /// <param name="amounts">The amount for each line, none twice.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="markSetUp">Whether the lines' categories are marked set up. Only saving a category's form does that,
    /// so an import passes false.</param>
    /// <returns>What was written for each line, or why it was refused: the month isn't a month of the year or is
    /// frozen, an amount is below zero or above the stored maximum, a line is in it twice, or the budget has no such line.</returns>
    public Result<IReadOnlyList<CommittedLine>, BudgetError> Commit(
        int fromMonth,
        IReadOnlyList<LineAmount> amounts,
        DateOnly currentMonth,
        bool markSetUp = true)
    {
        if (fromMonth is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(fromMonth);
        }

        if (BudgetCalendar.StateOf(Year, fromMonth, currentMonth) == BudgetMonthState.Frozen)
        {
            return new CommitMonthFrozenError(fromMonth);
        }

        if (amounts.Select(a => a.LineId).Distinct().Count() != amounts.Count)
        {
            return new InvalidCommitError("A line can only be committed once at a time.");
        }

        if (amounts.Any(a => a.Amount.Amount < 0))
        {
            return new InvalidCommitError("An amount can't be below zero.");
        }

        if (amounts.Any(a => !a.Amount.IsWithinStoredRange))
        {
            return new InvalidCommitError("An amount can be no more than R9 999 999 999 999 999.99.");
        }

        List<(Line Line, Money Amount)> lines = [];
        foreach (LineAmount amount in amounts)
        {
            Line? line = _lines.Find(l => l.Id == amount.LineId);
            if (line is null)
            {
                return new LineNotFoundError(amount.LineId);
            }

            if (WorkedOutProblem(line) is { } workedOut)
            {
                return workedOut;
            }

            lines.Add((line, amount.Amount));
        }

        List<CommittedLine> committed = [];
        foreach ((Line line, Money amount) in lines)
        {
            line.SetBaseline(fromMonth, amount);
            committed.Add(new CommittedLine(line.Id, Replan(line, currentMonth)));
            if (markSetUp)
            {
                _categories.Find(c => c.Id == line.CategoryId)?.MarkSetUp();
            }
        }

        AddDomainEvent(new PlanCommittedEvent(Id, fromMonth, committed.Select(c => c.LineId).ToList()));

        return committed;
    }

    /// <summary>
    /// Overrides one month of a line: the month plans the amount given instead of what the plan works out, and keeps
    /// the calculated amount beneath it. The override survives later recalculations, and overriding the month again
    /// replaces it. The line is recalculated from the current month to December. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, from 1 to 12. It can't be before the current month.</param>
    /// <param name="amount">The amount the month plans instead, not below zero.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What the month now plans, or why it was refused: the month isn't a month of the year or is frozen, the
    /// amount is below zero, the budget has no such line, or it would make a package's funds more than the package.</returns>
    public Result<PlannedAmount, BudgetError> Override(LineId lineId, int month, Money amount, DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
        {
            return new OverrideMonthFrozenError(month);
        }

        if (amount.Amount < 0)
        {
            return new InvalidOverrideError();
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (FundsProblem(line, id => id == lineId ? [.. line.Overrides.Where(o => o.Month != month), new Override(month, amount)] : OverridesOf(id), currentMonth) is { } funds)
        {
            return funds;
        }

        line.SetOverride(month, amount);
        PlannedAmount planned = Replan(line, currentMonth).Single(p => p.Month == month);

        AddDomainEvent(new LineOverriddenEvent(Id, lineId, month));

        return planned;
    }

    /// <summary>
    /// Removes the override on one month of a line, so the month plans what the plan works out again. The line is
    /// recalculated from the current month to December. Only the current month or a later one can change: an override
    /// on a frozen month stays. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, from 1 to 12. It can't be before the current month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What the month now plans, the calculated amount, or why it was refused: the month isn't a month of the
    /// year or is frozen, the budget has no such line, the month has no override, or without it a package's funds would be more
    /// than the package.</returns>
    public Result<PlannedAmount, BudgetError> RemoveOverride(LineId lineId, int month, DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
        {
            return new OverrideMonthFrozenError(month);
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (!line.Overrides.Any(o => o.Month == month))
        {
            return new OverrideNotFoundError(lineId, month);
        }

        if (FundsProblem(line, id => id == lineId ? [.. line.Overrides.Where(o => o.Month != month)] : OverridesOf(id), currentMonth) is { } funds)
        {
            return funds;
        }

        line.RemoveOverride(month);

        PlannedAmount planned = Replan(line, currentMonth).Single(p => p.Month == month);

        TakeOutSpentRemovals();
        AddDomainEvent(new LineOverrideRemovedEvent(Id, lineId, month));

        return planned;
    }

    /// <summary>
    /// Adds a yearly change to a line: its baseline rises (or falls) by a percentage or an amount from a month to
    /// December, and the change keeps its rate so year copy can plan it again in next year. The line is recalculated
    /// from the current month to December. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="fromMonth">The month, from 1 to 12, it starts in. It can't be before the current month.</param>
    /// <param name="percent">The percentage, such as 10 for +10%. It can't take the line below zero, so not below
    /// -100. Give this or <paramref name="amount"/>, not both.</param>
    /// <param name="amount">The amount in rand the baseline rises by, or falls by when negative. Give this or
    /// <paramref name="percent"/>, not both.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The yearly change, or why it was refused: the month isn't a month of the year or is frozen, it isn't
    /// exactly one of a percentage or an amount, the percentage is below -100, or the budget has no such line.</returns>
    public Result<YearlyChange, BudgetError> AddYearlyChange(
        LineId lineId,
        int fromMonth,
        decimal? percent,
        Money? amount,
        DateOnly currentMonth)
    {
        if (YearlyChangeProblem(fromMonth, percent, amount, currentMonth) is { } problem)
        {
            return problem;
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (WorkedOutProblem(line) is { } workedOut)
        {
            return workedOut;
        }

        YearlyChange yearly = line.AddYearlyChange(YearlyChangeId.NewId(), fromMonth, percent, amount);
        Replan(line, currentMonth);

        AddDomainEvent(new LineYearlyChangeAddedEvent(Id, lineId, yearly.Id, fromMonth));

        return yearly;
    }

    /// <summary>
    /// Removes a yearly change from a line and recalculates the line from the current month to December. Months
    /// before the current month are frozen and keep what they planned. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="yearlyChangeId">The yearly change.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the budget has no such line, or the line has no such yearly change.</returns>
    public UnitResult<BudgetError> RemoveYearlyChange(LineId lineId, YearlyChangeId yearlyChangeId, DateOnly currentMonth)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (!line.RemoveYearlyChange(yearlyChangeId))
        {
            return new YearlyChangeNotFoundError(yearlyChangeId);
        }

        Replan(line, currentMonth);

        TakeOutSpentRemovals();
        AddDomainEvent(new LineYearlyChangeRemovedEvent(Id, lineId, yearlyChangeId));

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Gives an event line an amount in one month: the month plans the amount, and every month without one plans R0.
    /// Setting the month again replaces its amount. The line is recalculated from the current month to December.
    /// Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line, which must be an event line.</param>
    /// <param name="month">The month, from 1 to 12. It can't be before the current month.</param>
    /// <param name="amount">The amount the month plans, not below zero.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What the month now plans, or why it was refused: the month isn't a month of the year or is frozen, the
    /// amount is below zero, the budget has no such line, or the line isn't an event line.</returns>
    public Result<PlannedAmount, BudgetError> SetEventAmount(LineId lineId, int month, Money amount, DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
        {
            return new EventAmountMonthFrozenError(month);
        }

        if (amount.Amount < 0)
        {
            return new InvalidEventAmountError();
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (line.LineType != LineType.Event)
        {
            return new NotAnEventLineError(lineId);
        }

        line.SetEventAmount(month, amount);
        PlannedAmount planned = Replan(line, currentMonth).Single(p => p.Month == month);

        AddDomainEvent(new LineEventAmountSetEvent(Id, lineId, month));

        return planned;
    }

    /// <summary>
    /// Removes an event line's amount in one month, so the month plans R0 again. The line is recalculated from the
    /// current month to December. Only the current month or a later one can change. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line, which must be an event line.</param>
    /// <param name="month">The month, from 1 to 12. It can't be before the current month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What the month now plans, or why it was refused: the month isn't a month of the year or is frozen, the
    /// budget has no such line, the line isn't an event line, or the month has no amount.</returns>
    public Result<PlannedAmount, BudgetError> RemoveEventAmount(LineId lineId, int month, DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
        {
            return new EventAmountMonthFrozenError(month);
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (line.LineType != LineType.Event)
        {
            return new NotAnEventLineError(lineId);
        }

        if (!line.RemoveEventAmount(month))
        {
            return new EventAmountNotFoundError(lineId, month);
        }

        PlannedAmount planned = Replan(line, currentMonth).Single(p => p.Month == month);

        TakeOutSpentRemovals();
        AddDomainEvent(new LineEventAmountRemovedEvent(Id, lineId, month));

        return planned;
    }

    /// <summary>
    /// Adds a conditional change to a line: its amount rises (or falls) by a percentage or an amount from the month of
    /// a trigger onwards, and moves when the trigger moves. The line is recalculated from the current month to
    /// December. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="triggerId">The trigger whose month it starts in.</param>
    /// <param name="percent">The percentage, such as 10 for +10%. It can't take the line below zero, so not below
    /// -100. Give this or <paramref name="amount"/>, not both.</param>
    /// <param name="amount">The amount in rand the line rises by, or falls by when negative. Give this or
    /// <paramref name="percent"/>, not both.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The conditional change, or why it was refused: it isn't exactly one of a percentage or an amount, the
    /// percentage is below -100, or the budget has no such line or trigger.</returns>
    public Result<ConditionalChange, BudgetError> AddConditionalChange(
        LineId lineId,
        TriggerId triggerId,
        decimal? percent,
        Money? amount,
        DateOnly currentMonth)
    {
        if ((percent is null) == (amount is null))
        {
            return new InvalidConditionalChangeError("A conditional change is a percentage or an amount, not both and not neither.");
        }

        if (percent is < -100m)
        {
            return new InvalidConditionalChangeError("A conditional change can't take a line below zero, so a percentage can't be below -100.");
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (!_triggers.Exists(t => t.Id == triggerId))
        {
            return new TriggerNotFoundError(triggerId);
        }

        if (WorkedOutProblem(line) is { } workedOut)
        {
            return workedOut;
        }

        ConditionalChange conditional = line.AddConditionalChange(triggerId, percent, amount);
        Replan(line, currentMonth);

        AddDomainEvent(new LineConditionalChangeAddedEvent(Id, lineId, conditional.Id, triggerId));

        return conditional;
    }

    /// <summary>
    /// Removes a conditional change from a line and recalculates the line from the current month to December. Months
    /// before the current month are frozen and keep what they planned. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="conditionalChangeId">The conditional change.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the budget has no such line, or the line has no such conditional
    /// change.</returns>
    public UnitResult<BudgetError> RemoveConditionalChange(
        LineId lineId,
        ConditionalChangeId conditionalChangeId,
        DateOnly currentMonth)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (!line.RemoveConditionalChange(conditionalChangeId))
        {
            return new ConditionalChangeNotFoundError(conditionalChangeId);
        }

        Replan(line, currentMonth);

        TakeOutSpentRemovals();
        AddDomainEvent(new LineConditionalChangeRemovedEvent(Id, lineId, conditionalChangeId));

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Adds a seasonal variation to a line: its amount rises (or falls) by a percentage or an amount in the chosen
    /// months only, and every other month plans what it would without it. The variation keeps its months and rate so
    /// year copy can carry it. The line is recalculated from the current month to December: a variation naming some
    /// months before the current month applies to its open months only, and the frozen ones keep what they planned.
    /// Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line, which can't be an event line: it has no baseline to vary.</param>
    /// <param name="months">The months, each from 1 to 12, at least one and none twice. At least one can't be before
    /// the current month.</param>
    /// <param name="percent">The percentage, such as 25 for +25%. It can't take the line below zero, so not below
    /// -100. Give this or <paramref name="amount"/>, not both.</param>
    /// <param name="amount">The amount in rand the line rises by, or falls by when negative. Give this or
    /// <paramref name="percent"/>, not both.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The seasonal variation, or why it was refused: a month isn't a month of the year, no month is open, the
    /// months are none or repeat, it isn't exactly one of a percentage or an amount, the percentage is below -100, the
    /// line is an event line, or the budget has no such line.</returns>
    public Result<SeasonalVariation, BudgetError> AddSeasonalVariation(
        LineId lineId,
        IReadOnlyCollection<int> months,
        decimal? percent,
        Money? amount,
        DateOnly currentMonth)
    {
        if (SeasonalVariationProblem(months, percent, amount, currentMonth) is { } problem)
        {
            return problem;
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (WorkedOutProblem(line) is { } workedOut)
        {
            return workedOut;
        }

        if (line.LineType == LineType.Event)
        {
            return new InvalidSeasonalVariationError("An event line plans its own amounts in chosen months, so it has no baseline to vary.");
        }

        // The variation can't reach back: months that are frozen now were never shaped by it
        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        SeasonalVariation variation = line.AddSeasonalVariation(SeasonalVariationId.NewId(), months, firstOpenMonth, percent, amount);
        Replan(line, currentMonth);

        AddDomainEvent(new LineSeasonalVariationAddedEvent(Id, lineId, variation.Id, variation.Months));

        return variation;
    }

    /// <summary>
    /// Removes a seasonal variation from a line and recalculates the line from the current month to December. Months
    /// before the current month are frozen and keep what they planned. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="seasonalVariationId">The seasonal variation.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the budget has no such line, or the line has no such seasonal
    /// variation.</returns>
    public UnitResult<BudgetError> RemoveSeasonalVariation(
        LineId lineId,
        SeasonalVariationId seasonalVariationId,
        DateOnly currentMonth)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (!line.RemoveSeasonalVariation(seasonalVariationId))
        {
            return new SeasonalVariationNotFoundError(seasonalVariationId);
        }

        Replan(line, currentMonth);

        TakeOutSpentRemovals();
        AddDomainEvent(new LineSeasonalVariationRemovedEvent(Id, lineId, seasonalVariationId));

        return UnitResult.Success<BudgetError>();
    }

    // Recalculates a line from the current month with every trigger at the month it is expected in now, then the lines
    // that follow it and the lines that follow those, in the order each one is worked out after what it follows. A
    // payslip's net pay, a percentage line and the home loan's interest and capital are worked out from what they follow
    // instead of from typed amounts: an earnings line recalculates the lines that follow its payslip's gross, and net
    // pay follows every line of its payslip
    private IReadOnlyList<PlannedAmount> Replan(Line line, DateOnly currentMonth)
    {
        IReadOnlyList<PlannedAmount> written = ReplanOne(line, currentMonth);
        foreach (LineId follower in Graph().FollowersInOrder(WithHomeLoanLines([line.Id]), includeRoots: true).Where(id => id != line.Id))
        {
            ReplanOne(_lines.Find(l => l.Id == follower)!, currentMonth);
        }

        return written;
    }

    private IReadOnlyList<PlannedAmount> ReplanOne(Line line, DateOnly currentMonth)
    {
        if (_payslips.Find(p => p.NetPayLineId == line.Id) is { } ownNetPay)
        {
            return ReplanNetPay(ownNetPay, line, currentMonth);
        }

        if (HomeLoan is { } loan && loan.WorksOut(line.Id))
        {
            return line.ReplanCalculated(Year, currentMonth, WorkedOutByHomeLoan(loan, line, HomeLoanMonths(currentMonth)));
        }

        if (_payslips.Find(p => p.KnownTaxLineId == line.Id) is { } taxed)
        {
            return line.ReplanCalculated(Year, currentMonth, month => TaxFor(taxed, month, StoredAmount));
        }

        if (PackageUsing(line.Id) is { } package)
        {
            return line.ReplanCalculated(Year, currentMonth, WorkedOutByPackage(package, line, StoredAmount));
        }

        return line.Percentage is { } percentage
            ? line.ReplanCalculated(Year, currentMonth, month => PayslipCalculator.PercentOf(percentage.Rate, BaseAmountFor(percentage, month, StoredAmount)))
            : line.Replan(Year, currentMonth, _triggers.ToDictionary(t => t.Id, t => t.ExpectedMonth));
    }

    private IReadOnlyList<PlannedAmount> ReplanNetPay(Payslip payslip, Line netPay, DateOnly currentMonth) =>
        netPay.ReplanCalculated(Year, currentMonth, month => PayslipCalculator.NetPay(PayslipLinesFor(payslip, month, StoredAmount)));

    // What a payslip's last known tax makes its tax for a month, as amountOf reads each line
    private Money TaxFor(Payslip payslip, int month, Func<LineId, int, Money> amountOf) =>
        PayslipCalculator.Tax(payslip.KnownTaxes, month, PayslipCalculator.TaxableIncome(PayslipLinesFor(payslip, month, amountOf)));

    // What a line plans for a month as stored; a month nothing is planned for plans R0
    private static Money StoredAmount(Line line, int month) =>
        line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount ?? Money.Zero(PlanCalculator.Currency);

    private Money StoredAmount(LineId lineId, int month) =>
        _lines.Find(l => l.Id == lineId) is { } line ? StoredAmount(line, month) : Money.Zero(PlanCalculator.Currency);

    // What a percentage's base plans for a month, as amountOf reads each line: a line's amount, an override included,
    // or a payslip's gross
    private Money BaseAmountFor(Percentage percentage, int month, Func<LineId, int, Money> amountOf)
    {
        if (percentage.Base.LineId is { } lineId)
        {
            return amountOf(lineId, month);
        }

        Payslip? payslip = _payslips.Find(p => p.Id == percentage.Base.PayslipId);
        return payslip is null
            ? Money.Zero(PlanCalculator.Currency)
            : PayslipCalculator.Gross(PayslipLinesFor(payslip, month, amountOf));
    }

    // What each of a payslip's lines plans for a month, as amountOf reads each line
    private IEnumerable<PayslipAmount> PayslipLinesFor(Payslip payslip, int month, Func<LineId, int, Money> amountOf) =>
        _lines
            .Where(l => l.PayslipId == payslip.Id && l.PayslipKind is not null)
            .Select(l => new PayslipAmount(l.PayslipKind!.Value, amountOf(l.Id, month), l.IsTaxed));

    /// <summary>
    /// Reads a payslip's taxable income for each month of the year: its earnings plus the company contributions that are
    /// taxed, less deductions before tax, as the lines plan them. A month nothing is planned for reads R0. It is worked out on each
    /// read and not stored.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <returns>The taxable income of months 1 to 12, or why it can't be read: the payslip isn't in the budget.</returns>
    public Result<IReadOnlyList<Money>, BudgetError> TaxableIncome(PayslipId payslipId)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        if (payslip is null)
        {
            return new PayslipNotFoundError(payslipId);
        }

        return Result.Success<IReadOnlyList<Money>, BudgetError>(
            [.. Enumerable.Range(1, PlanCalculator.MonthsInYear)
                .Select(month => PayslipCalculator.TaxableIncome(PayslipLinesFor(payslip, month, StoredAmount)))]);
    }

    // Why a yearly change is refused whatever line it is to, in the plan or in a proposal
    private BudgetError? YearlyChangeProblem(int fromMonth, decimal? percent, Money? amount, DateOnly currentMonth)
    {
        if (fromMonth is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(fromMonth);
        }

        if (BudgetCalendar.StateOf(Year, fromMonth, currentMonth) == BudgetMonthState.Frozen)
        {
            return new YearlyChangeMonthFrozenError(fromMonth);
        }

        if ((percent is null) == (amount is null))
        {
            return new InvalidYearlyChangeError("A yearly change is a percentage or an amount, not both and not neither.");
        }

        if (percent is < -100m)
        {
            return new InvalidYearlyChangeError("A yearly change can't take a line below zero, so a percentage can't be below -100.");
        }

        return null;
    }

    // Why a seasonal variation is refused whatever line it is to, in the plan or in a proposal
    private BudgetError? SeasonalVariationProblem(IReadOnlyCollection<int> months, decimal? percent, Money? amount, DateOnly currentMonth)
    {
        foreach (int month in months)
        {
            if (month is < 1 or > PlanCalculator.MonthsInYear)
            {
                return new InvalidMonthError(month);
            }
        }

        if (months.Count == 0)
        {
            return new InvalidSeasonalVariationError("A seasonal variation needs at least one month.");
        }

        if (months.Distinct().Count() != months.Count)
        {
            return new InvalidSeasonalVariationError("A seasonal variation can't name the same month twice.");
        }

        if ((percent is null) == (amount is null))
        {
            return new InvalidSeasonalVariationError("A seasonal variation is a percentage or an amount, not both and not neither.");
        }

        if (percent is < -100m)
        {
            return new InvalidSeasonalVariationError("A seasonal variation can't take a line below zero, so a percentage can't be below -100.");
        }

        if (months.All(month => BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen))
        {
            return new SeasonalVariationMonthsFrozenError();
        }

        return null;
    }
}

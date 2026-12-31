using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's home loan, which works out its interest and capital lines from what is owed.
/// </summary>
public sealed partial class Budget
{
    /// <summary>The top-level category new lines of the home loan go in, unless the household gives another name.</summary>
    public const string HomeLoanCategoryName = "Home loan";

    private const string RepaymentCategoryName = "Repayment";
    private const string CostsCategoryName = "Costs";

    /// <summary>
    /// Gets the budget's home loan, or <see langword="null"/> when it has none.
    /// </summary>
    public HomeLoan? HomeLoan { get; private set; }

    /// <summary>
    /// Sets up the home loan, and plans its interest and capital in every open month after the month at the end of which
    /// it is owed. The new lines are made in a "Home loan" category, under "Repayment" and "Costs". A line the budget has
    /// keeps its category, history and payers. One used for the interest or the capital loses its typed changes and its
    /// overrides from the first month the loan plans, or the current month when that is later, and stops following
    /// inflation. Nothing changes when it is refused.
    /// </summary>
    /// <param name="setup">What to set up.</param>
    /// <param name="members">The members, among those the payers name, who have signed in.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="rentalUnits">The rental units, among those the rental share names, that exist.</param>
    /// <returns>The home loan, or why it can't be set up: the budget has one, what is owed, its month or the months left
    /// aren't allowed, no interest rate counts yet, a line can't be used, the rental share is wrong, a cost is below zero, the
    /// payers are wrong, or the category for the new lines has lines of its own.</returns>
    public Result<HomeLoan, BudgetError> SetUpHomeLoan(
        HomeLoanSetup setup,
        IReadOnlySet<UserId> members,
        DateOnly currentMonth,
        IReadOnlySet<RentalUnitId>? rentalUnits = null)
    {
        if (HomeLoan is not null)
        {
            return new HomeLoanExistsError(Year);
        }

        if (setup.Owed.Amount <= 0m || !setup.Owed.IsWithinStoredRange)
        {
            return new InvalidHomeLoanOwedError();
        }

        DateOnly owedAtEndOf = new(setup.OwedAtEndOf.Year, setup.OwedAtEndOf.Month, 1);
        if (HomeLoanMonthProblem(owedAtEndOf, currentMonth) is { } monthProblem)
        {
            return monthProblem;
        }

        if (setup.MonthsLeft is < 1 or > HomeLoan.MaxMonthsLeft)
        {
            return new InvalidHomeLoanMonthsLeftError(setup.MonthsLeft);
        }

        DateOnly firstMonth = owedAtEndOf.AddMonths(1);
        List<HomeLoanRate> rates = RatesFrom(setup.Rates, Year, firstMonth);
        if (rates.Count == 0 || rates[0].CountsFrom > firstMonth)
        {
            return new HomeLoanRateMissingError(firstMonth);
        }

        List<(HomeLoanLineKind Kind, HomeLoanLineChoice Choice)> choices = [.. setup.Choices()];
        if (HomeLoanLinesProblem(choices) is { } linesProblem)
        {
            return linesProblem;
        }

        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        rentalUnits ??= new HashSet<RentalUnitId>();
        if (setup.RentalShare is { } asked && HomeLoanRentalShareProblem(asked, setup, firstOpenMonth, rentalUnits) is { } shareProblem)
        {
            return shareProblem;
        }

        string categoryName = HomeLoanCategoryName;
        if (choices.Exists(choice => choice.Choice is NewHomeLoanLine))
        {
            if (NewHomeLoanLinesProblem(setup, members, out categoryName) is { } newLinesProblem)
            {
                return newLinesProblem;
            }
        }

        Dictionary<HomeLoanLineKind, LineId> lines = [];
        List<Line> typed = [];
        foreach ((HomeLoanLineKind kind, HomeLoanLineChoice choice) in choices)
        {
            switch (choice)
            {
                case ExistingHomeLoanLine existing:
                    lines[kind] = existing.LineId;
                    break;
                case NewHomeLoanLine made:
                    Line line = AddHomeLoanLine(kind, categoryName, setup.Payers, members);
                    lines[kind] = line.Id;
                    if (made.Amount is { } amount && kind is not (HomeLoanLineKind.Interest or HomeLoanLineKind.Capital))
                    {
                        line.SetBaseline(firstOpenMonth, amount);
                        typed.Add(line);
                    }

                    break;
            }
        }

        HomeLoan loan = HomeLoan.Create(Id, setup.Owed, owedAtEndOf, setup.MonthsLeft, rates, lines);
        int plansFrom = firstMonth.Year > Year ? PlanCalculator.MonthsInYear + 1 : Math.Max(firstOpenMonth, firstMonth.Month);
        foreach (LineId workedOut in new[] { loan.InterestLineId, loan.CapitalLineId })
        {
            Line line = _lines.Find(l => l.Id == workedOut)!;
            line.ClearTypedFrom(plansFrom);
            SetFollowsInflation(line, false);
        }

        HomeLoan = loan;
        TakeOutSpentRemovals();
        Replan(_lines.Find(l => l.Id == loan.InterestLineId)!, currentMonth);
        typed.ForEach(line => Replan(line, currentMonth));
        AddDomainEvent(new HomeLoanSetUpEvent(Id, loan.Id));
        if (setup.RentalShare is { } share)
        {
            SetRentalShare(loan.InterestLineId, share.RentalUnitId, firstOpenMonth, share.Percent, currentMonth, rentalUnits);
            if (loan.HomeownersInsuranceLineId is { } insurance)
            {
                SetRentalShare(insurance, share.RentalUnitId, firstOpenMonth, share.Percent, currentMonth, rentalUnits);
            }
        }

        return loan;
    }

    /// <summary>
    /// Removes the home loan and keeps its lines. The interest and the capital keep what they plan from the current month
    /// as typed amounts, as when a percentage is cleared.
    /// </summary>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it can't be removed: the budget has no home loan.</returns>
    public UnitResult<BudgetError> RemoveHomeLoan(DateOnly currentMonth)
    {
        if (HomeLoan is not { } loan)
        {
            return new HomeLoanNotFoundError(Year);
        }

        List<Line> workedOut = [.. _lines.Where(line => loan.WorksOut(line.Id))];
        workedOut.ForEach(line => line.TypeOpenMonths(BudgetCalendar.FirstOpenMonth(Year, currentMonth)));
        HomeLoan = null;
        workedOut.ForEach(line => Replan(line, currentMonth));
        AddDomainEvent(new HomeLoanRemovedEvent(Id, loan.Id));

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// The months at the end of which the home loan can be owed when it is set up: from last year's December to the
    /// current month.
    /// </summary>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The months, the first one first, or why there is none: the year is over, or it is too early for it.</returns>
    public Result<IReadOnlyList<DateOnly>, BudgetError> HomeLoanStartMonths(DateOnly currentMonth)
    {
        if (BudgetCalendar.FirstOpenMonth(Year, currentMonth) > PlanCalculator.MonthsInYear)
        {
            return new InvalidHomeLoanMonthError($"{Year} is over, so its budget can't change.");
        }

        DateOnly earliest = new DateOnly(Year, 1, 1).AddMonths(-1);
        int months = ((currentMonth.Year - earliest.Year) * PlanCalculator.MonthsInYear) + currentMonth.Month - earliest.Month + 1;

        return months < 1
            ? new InvalidHomeLoanMonthError($"The home loan can be set up in the {Year} budget from {MonthText(earliest)}.")
            : Enumerable.Range(0, months).Select(earliest.AddMonths).ToList();
    }

    /// <summary>
    /// Whether a line can be used for the home loan: an expense line that takes payments, isn't an event line, isn't on a
    /// payslip and doesn't follow another line.
    /// </summary>
    /// <param name="line">A line of the budget.</param>
    public static bool CanBeUsedForHomeLoan(Line line) => HomeLoanLineProblem(line) is null;

    /// Works out the home loan for the months of this year it covers. In a month that is over, what was recorded counts: the
    /// repayment as recorded, or else as planned, and only the extra payments that were made. Its interest is worked out at
    /// the rates that count now, so it can differ from the plan. The current month takes the
    /// planned extra payment, or what is recorded when that is more, and a coming month the planned one. An amount typed over
    /// a month counts as typed.
    /// </summary>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The months, the first one first. None without a home loan.</returns>
    public IReadOnlyList<HomeLoanMonth> HomeLoanMonths(DateOnly currentMonth) =>
        HomeLoan is { } loan
            ? HomeLoanMonths(loan, currentMonth, id => _lines.Find(l => l.Id == id)!.Overrides, StoredAmount)
            : [];

    /// <summary>
    /// Gives the home loan what is recorded on its lines. Nothing is planned again: call <see cref="PlanHomeLoan"/> for that.
    /// </summary>
    /// <param name="payments">The budget's payments. Those on other lines don't matter.</param>
    public void ReadHomeLoanPayments(IEnumerable<Payment> payments)
    {
        if (HomeLoan is { } loan)
        {
            loan.Payments = HomeLoanPayments.From(loan, payments);
        }
    }

    /// <summary>
    /// Plans the home loan's open months again, with the lines that follow them, from what is recorded and what month it is.
    /// </summary>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    public void PlanHomeLoan(DateOnly currentMonth)
    {
        if (HomeLoan is { } loan)
        {
            Replan(_lines.Find(l => l.Id == loan.InterestLineId)!, currentMonth);
        }
    }

    /// <summary>
    /// The days a withdrawal from the home loan can have: from the day after the month the loan started from, up to today.
    /// </summary>
    /// <param name="today">Today, from <see cref="BudgetCalendar.Today"/>.</param>
    /// <returns>The first and the last day, or why there is none: the budget has no home loan, or it starts later.</returns>
    public Result<(DateOnly First, DateOnly Last), BudgetError> HomeLoanWithdrawalDays(DateOnly today)
    {
        if (HomeLoan is not { } loan)
        {
            return new HomeLoanNotFoundError(Year);
        }

        DateOnly end = new(Year, PlanCalculator.MonthsInYear, 31);
        DateOnly last = today < end ? today : end;

        return loan.FirstMonth > last
            ? new InvalidHomeLoanWithdrawalDateError($"The home loan starts on {DayText(loan.FirstMonth)}, so it can't have a withdrawal yet.")
            : (loan.FirstMonth, last);
    }

    /// <summary>
    /// Adds a withdrawal to the home loan, and plans it again. It raises what is owed from its own day. Nothing changes when
    /// it is refused.
    /// </summary>
    /// <param name="date">The day it was drawn.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="today">Today, from <see cref="BudgetCalendar.Today"/>.</param>
    /// <returns>The withdrawal, or why it is refused: the budget has no home loan, the amount isn't allowed, or the date is
    /// before the loan started, after today or in another year.</returns>
    public Result<HomeLoanWithdrawal, BudgetError> AddHomeLoanWithdrawal(DateOnly date, Money amount, DateOnly today)
    {
        Result<(DateOnly First, DateOnly Last), BudgetError> days = HomeLoanWithdrawalDays(today);
        if (days.IsFailure)
        {
            return days.Error;
        }

        if (amount.Amount <= 0m || !amount.IsWithinStoredRange)
        {
            return new InvalidHomeLoanWithdrawalAmountError();
        }

        if (date < days.Value.First || date > days.Value.Last)
        {
            return new InvalidHomeLoanWithdrawalDateError($"Give a date from {DayText(days.Value.First)} to {DayText(days.Value.Last)}.");
        }

        HomeLoanWithdrawal withdrawal = new(HomeLoanWithdrawalId.NewId(), date, amount);
        HomeLoan!.Withdraw(withdrawal);
        PlanHomeLoan(new DateOnly(today.Year, today.Month, 1));
        AddDomainEvent(new HomeLoanWithdrawalAddedEvent(Id, withdrawal.Id));

        return withdrawal;
    }

    /// <summary>
    /// Removes a withdrawal from the home loan, and plans it again.
    /// </summary>
    /// <param name="withdrawalId">The withdrawal.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it can't be removed: the budget has no home loan, or the loan no such withdrawal.</returns>
    public UnitResult<BudgetError> RemoveHomeLoanWithdrawal(HomeLoanWithdrawalId withdrawalId, DateOnly currentMonth)
    {
        if (HomeLoan is not { } loan)
        {
            return new HomeLoanNotFoundError(Year);
        }

        if (!loan.TakeBack(withdrawalId))
        {
            return new HomeLoanWithdrawalNotFoundError(withdrawalId);
        }

        PlanHomeLoan(currentMonth);
        AddDomainEvent(new HomeLoanWithdrawalRemovedEvent(Id, withdrawalId));

        return UnitResult.Success<BudgetError>();
    }

    // The loan's months in this year, with the overrides and the planned amounts given
    private IReadOnlyList<HomeLoanMonth> HomeLoanMonths(
        HomeLoan loan,
        DateOnly currentMonth,
        Func<LineId, IReadOnlyCollection<Override>> overridesOf,
        Func<LineId, int, Money> plannedFor)
    {
        if (loan.FirstMonth.Year != Year)
        {
            return [];
        }

        IReadOnlyCollection<Override> interestTyped = overridesOf(loan.InterestLineId);
        IReadOnlyCollection<Override> capitalTyped = overridesOf(loan.CapitalLineId);

        KnownHomeLoanAmounts Known(DateOnly month)
        {
            IReadOnlyList<HomeLoanExtraPayment> paid = loan.Payments.ExtraIn(month.Month);
            Money? interest = interestTyped.FirstOrDefault(o => o.Month == month.Month)?.Amount;
            Money? capital = capitalTyped.FirstOrDefault(o => o.Month == month.Month)?.Amount;
            IReadOnlyCollection<HomeLoanMovement> movements =
            [
                .. month > currentMonth ? [] : paid,
                .. loan.Withdrawals
                    .Where(withdrawal => withdrawal.Date.Month == month.Month)
                    .Select(withdrawal => new HomeLoanDrawing(withdrawal.Date, withdrawal.Amount))
            ];

            if (month < currentMonth)
            {
                return RepaidIn(loan, month.Month, interest, capital) with { Movements = movements };
            }

            decimal planned = loan.ExtraPaymentsLineId is { } extraLine ? plannedFor(extraLine, month.Month).Amount : 0m;
            decimal stillToPay = month > currentMonth ? planned : Math.Max(0m, planned - paid.Sum(payment => payment.Amount.Amount));

            return new KnownHomeLoanAmounts(interest, capital, null, Money.Create(stillToPay, PlanCalculator.Currency).Value, movements);
        }

        return HomeLoanSchedule.Calculate(
            loan.Owed,
            loan.MonthsLeft,
            loan.Rates,
            loan.FirstMonth,
            PlanCalculator.MonthsInYear - loan.FirstMonth.Month + 1,
            Known);
    }

    // What was repaid in a month that is over: what is recorded on the interest and the capital together, or else what they
    // planned. A month that was over before the loan was set up may never have been planned, and is then worked out
    private KnownHomeLoanAmounts RepaidIn(HomeLoan loan, int month, Money? interestTyped, Money? capitalTyped)
    {
        if (loan.Payments.RepaidIn(month) is { } repaid)
        {
            return new KnownHomeLoanAmounts(interestTyped, null, repaid);
        }

        Money? Planned(LineId lineId) => _lines.Find(l => l.Id == lineId)!.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount;

        return (Planned(loan.InterestLineId), Planned(loan.CapitalLineId)) is ({ } interest, { } capital)
            ? new KnownHomeLoanAmounts(interestTyped, capitalTyped, Money.Create(interest.Amount + capital.Amount, PlanCalculator.Currency).Value)
            : new KnownHomeLoanAmounts(Planned(loan.InterestLineId), Planned(loan.CapitalLineId));
    }

    // What the loan works out for its interest or its capital line in a month, from the loan's months. A month before its
    // first one keeps what it planned
    private static Func<int, Money> WorkedOutByHomeLoan(HomeLoan loan, Line line, IReadOnlyList<HomeLoanMonth> months)
    {
        Dictionary<int, Money> amounts = months.ToDictionary(
            month => month.Month.Month,
            month => line.Id == loan.InterestLineId ? month.CalculatedInterest : month.CalculatedCapital);

        return month => amounts.TryGetValue(month, out Money amount)
            ? amount
            : line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.CalculatedAmount ?? Money.Zero(PlanCalculator.Currency);
    }

    private bool IsWorkedOutByHomeLoan(LineId lineId) => HomeLoan?.WorksOut(lineId) == true;

    // The interest and the capital are worked out together, so a change to one of them replans both
    private IReadOnlyCollection<LineId> WithHomeLoanLines(IReadOnlyCollection<LineId> lineIds) =>
        HomeLoan is { } loan && lineIds.Any(loan.WorksOut)
            ? [.. lineIds.Union([loan.InterestLineId, loan.CapitalLineId])]
            : lineIds;

    // Why a line of the plan takes no typed amounts, because the home loan, a known tax, its payslip's package or hourly rate, or its percentage works it out; nothing when it does
    private BudgetError? WorkedOutProblem(Line line) =>
        IsWorkedOutByHomeLoan(line.Id) ? new LineIsWorkedOutByHomeLoanError(line.Id)
        : FollowsKnownTax(line.Id) ? new LineFollowsKnownTaxError(line.Id)
        : PayUsing(line.Id) is { } pay ? pay.Refusal(line.Id)
        : line.Percentage is not null ? new LineIsCalculatedError(line.Id)
        : null;

    private BudgetError? HomeLoanMonthProblem(DateOnly owedAtEndOf, DateOnly currentMonth)
    {
        Result<IReadOnlyList<DateOnly>, BudgetError> months = HomeLoanStartMonths(currentMonth);
        if (months.IsFailure)
        {
            return months.Error;
        }

        if (months.Value.Contains(owedAtEndOf))
        {
            return null;
        }

        return new InvalidHomeLoanMonthError(months.Value is [DateOnly only]
            ? $"Give what you owe at the end of {MonthText(only)}."
            : $"Give what you owe at the end of a month from {MonthText(months.Value[0])} to {MonthText(months.Value[^1])}.");
    }

    private static string DayText(DateOnly day) => day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    private static string MonthText(DateOnly month) => month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    // Why the rental share can't be set on the interest and the homeowner's insurance; nothing when it can
    private BudgetError? HomeLoanRentalShareProblem(
        HomeLoanRentalShare share,
        HomeLoanSetup setup,
        int fromMonth,
        IReadOnlySet<RentalUnitId> rentalUnits)
    {
        if (share.Percent is < 0m or > RentalShare.MaxPercent)
        {
            return new InvalidRentalShareError("A rental share is from 0 to 100 percent of the line.");
        }

        if (!rentalUnits.Contains(share.RentalUnitId))
        {
            return new RentalUnitNotFoundError(share.RentalUnitId);
        }

        foreach (HomeLoanLineChoice? choice in new[] { setup.Interest, setup.HomeownersInsurance })
        {
            if (choice is ExistingHomeLoanLine existing
                && _lines.Find(l => l.Id == existing.LineId) is { } line
                && !line.RentalSharesFit(share.RentalUnitId, fromMonth, share.Percent, TriggerMonths))
            {
                return new InvalidRentalShareError($"The rental shares of {line.Name} can't add up to more than 100 percent in any month.");
            }
        }

        return null;
    }

    // The rates the loan uses this year: the one that counts on its first day, and those that start later in the year
    private static List<HomeLoanRate> RatesFrom(IEnumerable<Dated<InterestRate>> dated, int year, DateOnly firstMonth)
    {
        List<HomeLoanRate> rates = [.. dated.OrderBy(rate => rate.CountsFrom).Select(rate => new HomeLoanRate(rate.CountsFrom, rate.Value.Percent))];
        int first = rates.FindLastIndex(rate => rate.CountsFrom <= firstMonth);
        DateOnly end = new(Math.Max(year, firstMonth.Year), 12, 31);

        return [.. rates.Skip(Math.Max(first, 0)).Where(rate => rate.CountsFrom <= end)];
    }

    // Why a line the budget has can't be used for what it was chosen for; nothing when every one can
    private BudgetError? HomeLoanLinesProblem(IEnumerable<(HomeLoanLineKind Kind, HomeLoanLineChoice Choice)> choices)
    {
        HashSet<LineId> used = [];
        foreach ((HomeLoanLineKind kind, HomeLoanLineChoice choice) in choices)
        {
            if (choice is not ExistingHomeLoanLine { LineId: LineId lineId })
            {
                continue;
            }

            if (_lines.Find(l => l.Id == lineId) is not { } line)
            {
                return new LineNotFoundError(lineId);
            }

            string? reason = HomeLoanLineProblem(line)
                ?? (used.Add(lineId) ? null : $"{line.Name} is chosen twice. Choose another line.");
            if (reason is not null)
            {
                return new HomeLoanLineNotUsableError(kind, lineId, reason);
            }
        }

        return null;
    }

    private static string? HomeLoanLineProblem(Line line) => line switch
    {
        { Direction: not LineDirection.Expense } => $"{line.Name} is income. The home loan uses expense lines.",
        { PayslipId: not null } => $"{line.Name} is part of a payslip, so the home loan can't use it.",
        { LineType: LineType.Event } => $"{line.Name} is an event line, so the home loan can't use it.",
        { TakesPayments: false } => $"{line.Name} takes no payments, so the home loan can't use it.",
        { Percentage: not null } => $"{line.Name} follows another line. Clear its percentage first.",
        _ => null
    };

    // Why the new lines can't be made: their amounts, who pays for them or the category they go in; nothing when they can
    private BudgetError? NewHomeLoanLinesProblem(HomeLoanSetup setup, IReadOnlySet<UserId> members, out string categoryName)
    {
        categoryName = HomeLoanCategoryName;
        foreach ((_, HomeLoanLineChoice choice) in setup.Choices())
        {
            if (choice is NewHomeLoanLine { Amount: Money amount } && (amount.Amount < 0m || !amount.IsWithinStoredRange))
            {
                return new InvalidCommitError("An amount can't be below zero, and can be no more than R9 999 999 999 999 999.99.");
            }
        }

        if (PayersProblem(setup.Payers) is { } payersProblem)
        {
            return new InvalidPayersError(payersProblem);
        }

        if (ExistenceProblem(setup.Payers, null, members, new HashSet<BeneficiaryTagId>()) is { } missing)
        {
            return missing;
        }

        if (!TextRule.TryTrim(setup.CategoryName ?? HomeLoanCategoryName, Category.MaxNameLength, out string? trimmed))
        {
            return new InvalidCategoryNameError(setup.CategoryName);
        }

        // A category the household has is only used while it holds no lines, so nothing of theirs moves or mixes
        categoryName = trimmed;
        if (FindCategory(trimmed, parentId: null) is { } taken)
        {
            HashSet<CategoryId> within = [taken.Id, .. _categories.Where(c => c.ParentId == taken.Id).Select(c => c.Id)];
            if (_lines.Exists(line => within.Contains(line.CategoryId)))
            {
                return new CategoryNameTakenError(trimmed);
            }
        }

        return null;
    }

    private Category? FindCategory(string name, CategoryId? parentId) =>
        _categories.Find(c => c.ParentId == parentId && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    private Line AddHomeLoanLine(HomeLoanLineKind kind, string categoryName, IReadOnlyList<Payer> payers, IReadOnlySet<UserId> members)
    {
        (string name, string subcategoryName) = kind switch
        {
            HomeLoanLineKind.Interest => ("Interest", RepaymentCategoryName),
            HomeLoanLineKind.Capital => ("Capital", RepaymentCategoryName),
            HomeLoanLineKind.ExtraPayments => ("Extra payments", RepaymentCategoryName),
            HomeLoanLineKind.HomeownersInsurance => ("Homeowner's insurance", CostsCategoryName),
            HomeLoanLineKind.BondInsurance => ("Bond insurance", CostsCategoryName),
            HomeLoanLineKind.MonthlyFee => ("Bank's monthly fee", CostsCategoryName),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The home loan has no such line.")
        };
        bool isExtra = kind == HomeLoanLineKind.ExtraPayments;

        Category top = FindCategory(categoryName, parentId: null) ?? AddCategory(categoryName, parentId: null).Value;
        Category subcategory = FindCategory(subcategoryName, top.Id) ?? AddCategory(subcategoryName, top.Id).Value;
        subcategory.MarkSetUp();

        return AddLine(
            new NewLine(
                subcategory.Id,
                name,
                LineDirection.Expense,
                isExtra ? LineType.Variable : LineType.Fixed,
                [.. payers.Select(payer => payer with { })],
                Beneficiary.Household,
                CanBeCut: isExtra),
            members,
            new HashSet<BeneficiaryTagId>()).Value;
    }
}

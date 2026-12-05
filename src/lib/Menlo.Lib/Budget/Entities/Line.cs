using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// One thing the household earns or spends on, such as water or a salary. A line is part of its budget and is only
/// changed through it. It sits in a lowest-level category, has a direction and a line type, is paid by one or more
/// members by percentage, and is for a beneficiary.
/// </summary>
public sealed class Line : IEntity<LineId>, IAuditable
{
    /// <summary>The longest name a line can have.</summary>
    public const int MaxNameLength = 100;

    private readonly List<Payer> _payers = [];
    private readonly List<PayerChange> _payerChanges = [];
    private readonly List<DatedChange> _changes = [];
    private readonly List<YearlyChange> _yearlyChanges = [];
    private readonly List<ConditionalChange> _conditionalChanges = [];
    private readonly List<SeasonalVariation> _seasonalVariations = [];
    private readonly List<RentalShare> _rentalShares = [];
    private readonly List<Override> _overrides = [];
    private readonly List<EventAmount> _eventAmounts = [];
    private readonly List<PlannedAmount> _plannedAmounts = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private Line(
        LineId id,
        BudgetId budgetId,
        CategoryId categoryId,
        string name,
        LineDirection direction,
        LineType lineType,
        bool canBeCut,
        RentalUnitId? rentalUnitId,
        bool takesPayments,
        BeneficiaryKind beneficiaryKind,
        UserId? beneficiaryMemberId,
        BeneficiaryTagId? beneficiaryTagId,
        PayslipId? payslipId,
        PayslipKind? payslipKind,
        LineId? copiedFromLineId,
        UserId? createdBy,
        DateTimeOffset? createdAt,
        UserId? modifiedBy,
        DateTimeOffset? modifiedAt)
    {
        Id = id;
        BudgetId = budgetId;
        CategoryId = categoryId;
        Name = name;
        Direction = direction;
        LineType = lineType;
        CanBeCut = canBeCut;
        RentalUnitId = rentalUnitId;
        TakesPayments = takesPayments;
        BeneficiaryKind = beneficiaryKind;
        BeneficiaryMemberId = beneficiaryMemberId;
        BeneficiaryTagId = beneficiaryTagId;
        PayslipId = payslipId;
        PayslipKind = payslipKind;
        CopiedFromLineId = copiedFromLineId;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
        ModifiedBy = modifiedBy;
        ModifiedAt = modifiedAt;
    }

    /// <summary>
    /// Gets the unique identifier for this line.
    /// </summary>
    public LineId Id { get; }

    /// <summary>
    /// Gets the ID of the budget this line belongs to.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets the ID of the lowest-level category this line sits in.
    /// </summary>
    public CategoryId CategoryId { get; private set; }

    /// <summary>
    /// Gets the line's name, a label such as "Water" or "Salary".
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// Gets whether the line is income or an expense.
    /// </summary>
    public LineDirection Direction { get; }

    /// <summary>
    /// Gets how the line's actuals are judged against its plan.
    /// </summary>
    public LineType LineType { get; private set; }

    /// <summary>
    /// Gets whether the agent may suggest cutting this line. Off by default.
    /// </summary>
    public bool CanBeCut { get; private set; }

    /// <summary>
    /// Gets the rental unit the line is utility recovery for: an income line that records what a tenant pays back
    /// towards the unit's utilities, net, as received. It is empty for every other line.
    /// </summary>
    public RentalUnitId? RentalUnitId { get; private set; }

    /// <summary>
    /// Gets whether payments can be recorded on this line. On unless the line says otherwise, as payslip lines do: a
    /// split on a line that takes no payments is refused.
    /// </summary>
    public bool TakesPayments { get; private set; }

    /// <summary>
    /// Gets the members who pay for the line, with the share each pays. The shares are whole percentages that add to
    /// 100.
    /// </summary>
    public IReadOnlyList<Payer> Payers => _payers.AsReadOnly();

    /// <summary>
    /// Gets the line's changes of who pays, each from a month onwards. Every change keeps one row per payer; the rows
    /// of one month are that month's whole split.
    /// </summary>
    public IReadOnlyList<PayerChange> PayerChanges => _payerChanges.AsReadOnly();

    /// <summary>
    /// Gets the kind of beneficiary the line is for.
    /// </summary>
    public BeneficiaryKind BeneficiaryKind { get; private set; }

    /// <summary>
    /// Gets the member the line is for, when its beneficiary is a member.
    /// </summary>
    public UserId? BeneficiaryMemberId { get; private set; }

    /// <summary>
    /// Gets the beneficiary tag the line is for, when its beneficiary is a tag.
    /// </summary>
    public BeneficiaryTagId? BeneficiaryTagId { get; private set; }

    /// <summary>
    /// Gets who the line is for.
    /// </summary>
    public Beneficiary Beneficiary => Beneficiary.From(BeneficiaryKind, BeneficiaryMemberId, BeneficiaryTagId);

    /// <summary>
    /// Gets the line's dated changes: the baseline amounts it was committed with, each from a month onwards. There is
    /// at most one for a month.
    /// </summary>
    public IReadOnlyList<DatedChange> Changes => _changes.AsReadOnly();

    /// <summary>
    /// Gets the rental units' shares of the line, by dated change. Only an expense line has any.
    /// </summary>
    public IReadOnlyList<RentalShare> RentalShares => _rentalShares.AsReadOnly();

    /// <summary>
    /// Gets the line's yearly changes: rises or falls in the baseline from a month onwards, each keeping its rate so
    /// year copy can plan it again.
    /// </summary>
    public IReadOnlyList<YearlyChange> YearlyChanges => _yearlyChanges.AsReadOnly();

    /// <summary>
    /// Gets the line's conditional changes: rises or falls from a trigger's month onwards, which move with the trigger.
    /// </summary>
    public IReadOnlyList<ConditionalChange> ConditionalChanges => _conditionalChanges.AsReadOnly();

    /// <summary>
    /// Gets the line's seasonal variations: rises or falls in chosen months only. Each
    /// keeps its months and its rate so year copy can carry it.
    /// </summary>
    public IReadOnlyList<SeasonalVariation> SeasonalVariations => _seasonalVariations.AsReadOnly();

    /// <summary>
    /// Gets the line's overrides: amounts that replace what the plan works out for a month. There is at most one for a
    /// month.
    /// </summary>
    public IReadOnlyList<Override> Overrides => _overrides.AsReadOnly();

    /// <summary>
    /// Gets an event line's amounts: what it plans in the months chosen for it. Every other month plans R0. There is
    /// at most one for a month, and a line that isn't an event line has none.
    /// </summary>
    public IReadOnlyList<EventAmount> EventAmounts => _eventAmounts.AsReadOnly();

    /// <summary>
    /// Gets the amount the line plans for each month that has been planned. A month that no commit has reached has
    /// none, which reads as R0.
    /// </summary>
    public IReadOnlyList<PlannedAmount> PlannedAmounts => _plannedAmounts.AsReadOnly();

    /// <summary>
    /// Gets the payslip the line is part of, or <see langword="null"/> when it isn't a payslip line.
    /// </summary>
    public PayslipId? PayslipId { get; private set; }

    /// <summary>
    /// Gets what the line is on its payslip, or <see langword="null"/> when it isn't a payslip line.
    /// </summary>
    public PayslipKind? PayslipKind { get; private set; }

    /// <summary>
    /// Gets the line of last year's budget this line was copied from, so a line can be followed across years, or
    /// <see langword="null"/> when it was added to this year's budget.
    /// </summary>
    public LineId? CopiedFromLineId { get; }

    /// <inheritdoc />
    public UserId? CreatedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt { get; private set; }

    /// <inheritdoc />
    public UserId? ModifiedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt { get; private set; }

    /// <summary>
    /// Gets who pays for the line in a month: the split of the latest change that starts at or before it, or the
    /// line's own payers when no change has started yet.
    /// </summary>
    /// <param name="month">The month, from 1 to 12.</param>
    public IReadOnlyList<Payer> PayersFor(int month)
    {
        int? start = _payerChanges.Where(change => change.FromMonth <= month).Select(change => (int?)change.FromMonth).Max();
        return start is null
            ? Payers
            : [.. _payerChanges.Where(change => change.FromMonth == start).Select(change => new Payer(change.UserId, change.Percent))];
    }

    /// <summary>
    /// Sets who pays from a month onwards, replacing the split already starting in that month. Only the budget calls
    /// this, once it has checked its rules.
    /// </summary>
    internal void SetPayersFrom(int fromMonth, IEnumerable<Payer> payers)
    {
        _payerChanges.RemoveAll(change => change.FromMonth == fromMonth);
        _payerChanges.AddRange(payers.Select(payer => new PayerChange(fromMonth, payer.UserId, payer.Percent)));
    }

    /// <summary>
    /// Makes a new line for a budget. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static Line Create(
        BudgetId budgetId,
        CategoryId categoryId,
        string name,
        LineDirection direction,
        LineType lineType,
        IEnumerable<Payer> payers,
        Beneficiary beneficiary,
        bool canBeCut,
        RentalUnitId? rentalUnitId = null,
        bool takesPayments = true,
        PayslipId? payslipId = null,
        PayslipKind? payslipKind = null)
    {
        Line line = new(
            id: LineId.NewId(),
            budgetId: budgetId,
            categoryId: categoryId,
            name: name,
            direction: direction,
            lineType: lineType,
            canBeCut: canBeCut,
            rentalUnitId: rentalUnitId,
            takesPayments: takesPayments,
            beneficiaryKind: beneficiary.Kind,
            beneficiaryMemberId: beneficiary.MemberId,
            beneficiaryTagId: beneficiary.TagId,
            payslipId: payslipId,
            payslipKind: payslipKind,
            copiedFromLineId: null,
            createdBy: null,
            createdAt: null,
            modifiedBy: null,
            modifiedAt: null);
        line._payers.AddRange(payers);
        return line;
    }

    /// <summary>
    /// Makes next year's copy of this line, in next year's budget: the same line, under a new ID that points back at
    /// this one. Its baseline is this line's December baseline, with every dated change and yearly change applied, and
    /// the conditional changes of triggers that have happened folded in, from January. Its yearly changes are planned
    /// again at the same rate, and the conditional changes of triggers still expected carry, following next year's
    /// copy of the trigger. Its seasonal variations are carried, in the same months at the same rate. All twelve months are planned, since next year is entirely open. Overrides and actuals stay
    /// behind. Only the budget calls this.
    /// </summary>
    /// <param name="budgetId">Next year's budget.</param>
    /// <param name="categoryId">Next year's copy of this line's category.</param>
    /// <param name="payslipId">Next year's copy of this line's payslip, when it is a payslip line.</param>
    /// <param name="triggers">What year copy decided about the triggers.</param>
    internal Line CopyToNextYear(BudgetId budgetId, CategoryId categoryId, PayslipId? payslipId, TriggerCopy triggers)
    {
        Line copy = new(
            id: LineId.NewId(),
            budgetId: budgetId,
            categoryId: categoryId,
            name: Name,
            direction: Direction,
            lineType: LineType,
            canBeCut: CanBeCut,
            rentalUnitId: RentalUnitId,
            takesPayments: TakesPayments,
            beneficiaryKind: BeneficiaryKind,
            beneficiaryMemberId: BeneficiaryMemberId,
            beneficiaryTagId: BeneficiaryTagId,
            payslipId: payslipId,
            payslipKind: PayslipKind,
            copiedFromLineId: Id,
            createdBy: null,
            createdAt: null,
            modifiedBy: null,
            modifiedAt: null);
        copy._payers.AddRange(PayersFor(PlanCalculator.MonthsInYear).Select(payer => payer with { }));

        // An event line has no baseline: it keeps its amounts in their months, and plans R0 in every other
        if (LineType == LineType.Event)
        {
            copy._eventAmounts.AddRange(_eventAmounts.Select(e => new EventAmount(e.Month, e.Amount)));
            for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
            {
                Money planned = copy._eventAmounts.Find(e => e.Month == month)?.Amount ?? Money.Zero(PlanCalculator.Currency);
                copy._plannedAmounts.Add(new PlannedAmount(month, planned, planned));
            }

            return copy;
        }

        // A trigger that has happened is part of the baseline now; one still expected carries with its changes
        Money baseline = PlanCalculator.BaselineFor(
            _changes,
            _yearlyChanges,
            [.. _conditionalChanges.Where(c => triggers.Realized.Contains(c.TriggerId))],
            triggers.Months,
            PlanCalculator.MonthsInYear);
        copy._changes.Add(new DatedChange(1, baseline));

        // A rental unit keeps the share it ends the year with
        foreach (RentalUnitId unit in _rentalShares.Select(share => share.RentalUnitId).Distinct())
        {
            decimal ending = RentalShareFor(unit, PlanCalculator.MonthsInYear);
            if (ending > 0)
            {
                copy._rentalShares.Add(new RentalShare(unit, 1, ending));
            }
        }

        copy._yearlyChanges.AddRange(_yearlyChanges.Select(yearly => yearly.CopyToNextYear()));
        copy._conditionalChanges.AddRange(_conditionalChanges
            .Where(c => triggers.Carried.ContainsKey(c.TriggerId))
            .Select(c => c.CopyToNextYear(triggers.Carried[c.TriggerId].Id)));

        // A seasonal variation isn't part of the baseline, however it shapes December: it comes round again in its months
        copy._seasonalVariations.AddRange(_seasonalVariations.Select(v => v.CopyToNextYear()));
        Dictionary<TriggerId, int> nextMonths = triggers.Carried.Values.ToDictionary(t => t.Id, t => t.Month);
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            Money planned = PlanCalculator.BaselineFor(
                copy._changes,
                copy._yearlyChanges,
                copy._conditionalChanges,
                nextMonths,
                copy._seasonalVariations,
                month);
            copy._plannedAmounts.Add(new PlannedAmount(month, planned, planned));
        }

        return copy;
    }

    /// <summary>
    /// Renames the line. Only the budget calls this, once it has checked the name.
    /// </summary>
    internal void Rename(string name) => Name = name;

    /// <summary>
    /// Applies a member's changes to the line; what is <see langword="null"/> stays as it is. Only the budget calls
    /// this, once it has checked its rules.
    /// </summary>
    internal void Apply(
        string? name,
        CategoryId? categoryId,
        LineType? lineType,
        IReadOnlyList<Payer>? payers,
        Beneficiary? beneficiary,
        bool? canBeCut,
        PayslipId? payslipId = null,
        PayslipKind? payslipKind = null)
    {
        Name = name ?? Name;
        CategoryId = categoryId ?? CategoryId;
        LineType = lineType ?? LineType;
        CanBeCut = canBeCut ?? CanBeCut;

        if (payslipId is not null && payslipKind is not null)
        {
            // A payslip line takes no payments: its plan stands in as its actual
            PayslipId = payslipId;
            PayslipKind = payslipKind;
            TakesPayments = false;
        }

        if (payers is not null)
        {
            _payers.Clear();
            _payers.AddRange(payers);
        }

        if (beneficiary is not null)
        {
            BeneficiaryKind = beneficiary.Kind;
            BeneficiaryMemberId = beneficiary.MemberId;
            BeneficiaryTagId = beneficiary.TagId;
        }
    }

    /// <summary>
    /// Sets the baseline from a month onwards, replacing the change already starting in that month. A change from an
    /// earlier month leaves later ones in place. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal void SetBaseline(int month, Money amount)
    {
        DatedChange? existing = _changes.Find(change => change.Month == month);
        if (existing is null)
        {
            _changes.Add(new DatedChange(month, amount));
        }
        else
        {
            existing.Amount = amount;
        }
    }

    /// <summary>
    /// Gets the percentage of the line that belongs to a rental unit in a month: the latest rental share of the unit
    /// that starts at or before it, or 0 when it has none yet.
    /// </summary>
    /// <param name="rentalUnitId">The rental unit.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public decimal RentalShareFor(RentalUnitId rentalUnitId, int month) => _rentalShares
        .Where(share => share.RentalUnitId == rentalUnitId && share.FromMonth <= month)
        .OrderByDescending(share => share.FromMonth)
        .Select(share => share.Percent)
        .FirstOrDefault();

    /// <summary>
    /// Whether setting a rental unit's share would still leave the line's rental units with 100 percent or less of it
    /// in every month from that month to December.
    /// </summary>
    internal bool RentalSharesFit(RentalUnitId rentalUnitId, int fromMonth, decimal percent)
    {
        List<RentalShare> after = [.. _rentalShares.Where(share => share.RentalUnitId != rentalUnitId || share.FromMonth != fromMonth)];
        after.Add(new RentalShare(rentalUnitId, fromMonth, percent));

        for (int month = fromMonth; month <= PlanCalculator.MonthsInYear; month++)
        {
            decimal shared = after
                .GroupBy(share => share.RentalUnitId)
                .Sum(unit => unit.Where(share => share.FromMonth <= month).OrderByDescending(share => share.FromMonth).Select(share => share.Percent).FirstOrDefault());
            if (shared > RentalShare.MaxPercent)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Sets a rental unit's share from a month onwards, replacing the share already starting in that month. A share
    /// from an earlier month leaves later ones in place. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal void SetRentalShare(RentalUnitId rentalUnitId, int fromMonth, decimal percent)
    {
        RentalShare? existing = _rentalShares.Find(share => share.RentalUnitId == rentalUnitId && share.FromMonth == fromMonth);
        if (existing is null)
        {
            _rentalShares.Add(new RentalShare(rentalUnitId, fromMonth, percent));
        }
        else
        {
            existing.Percent = percent;
        }
    }

    /// <summary>
    /// Adds a yearly change. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal YearlyChange AddYearlyChange(int fromMonth, decimal? percent, Money? amount)
    {
        YearlyChange yearly = new(YearlyChangeId.NewId(), fromMonth, percent, amount);
        _yearlyChanges.Add(yearly);
        return yearly;
    }

    /// <summary>
    /// Adds a seasonal variation. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal SeasonalVariation AddSeasonalVariation(IEnumerable<int> months, int appliesFromMonth, decimal? percent, Money? amount)
    {
        SeasonalVariation variation = new(SeasonalVariationId.NewId(), [.. months], appliesFromMonth, percent, amount);
        _seasonalVariations.Add(variation);
        return variation;
    }

    /// <summary>
    /// Removes a seasonal variation. Only the budget calls this.
    /// </summary>
    /// <returns>Whether the line had it.</returns>
    internal bool RemoveSeasonalVariation(SeasonalVariationId id) => _seasonalVariations.RemoveAll(v => v.Id == id) > 0;

    /// <summary>
    /// Adds a conditional change. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal ConditionalChange AddConditionalChange(TriggerId triggerId, decimal? percent, Money? amount)
    {
        ConditionalChange conditional = new(ConditionalChangeId.NewId(), triggerId, percent, amount);
        _conditionalChanges.Add(conditional);
        return conditional;
    }

    /// <summary>
    /// Removes a conditional change. Only the budget calls this.
    /// </summary>
    /// <returns>Whether the line had it.</returns>
    internal bool RemoveConditionalChange(ConditionalChangeId id) => _conditionalChanges.RemoveAll(c => c.Id == id) > 0;

    /// <summary>
    /// Removes a yearly change. Only the budget calls this.
    /// </summary>
    /// <returns>Whether the line had it.</returns>
    internal bool RemoveYearlyChange(YearlyChangeId id) => _yearlyChanges.RemoveAll(y => y.Id == id) > 0;

    /// <summary>
    /// Overrides one month, replacing the override already on it. Only the budget calls this, once it has checked its
    /// rules.
    /// </summary>
    internal void SetOverride(int month, Money amount)
    {
        Override? existing = _overrides.Find(o => o.Month == month);
        if (existing is null)
        {
            _overrides.Add(new Override(month, amount));
        }
        else
        {
            existing.Amount = amount;
        }
    }

    /// <summary>
    /// Removes the override on one month. Only the budget calls this, once it has checked its rules.
    /// </summary>
    /// <returns>Whether the month had an override to remove.</returns>
    internal bool RemoveOverride(int month) => _overrides.RemoveAll(o => o.Month == month) > 0;

    /// <summary>
    /// Sets an event line's amount in one month, replacing the amount already on it. Only the budget calls this, once
    /// it has checked its rules.
    /// </summary>
    internal void SetEventAmount(int month, Money amount)
    {
        EventAmount? existing = _eventAmounts.Find(e => e.Month == month);
        if (existing is null)
        {
            _eventAmounts.Add(new EventAmount(month, amount));
        }
        else
        {
            existing.Amount = amount;
        }
    }

    /// <summary>
    /// Removes an event line's amount in one month. Only the budget calls this, once it has checked its rules.
    /// </summary>
    /// <returns>Whether the month had an amount to remove.</returns>
    internal bool RemoveEventAmount(int month) => _eventAmounts.RemoveAll(e => e.Month == month) > 0;

    /// <summary>
    /// Recalculates the planned amounts from the current month to December, overrides on top, and stores them. A frozen
    /// month is never written. Only the budget calls this.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="triggerMonths">The month each of the budget's triggers is expected in.</param>
    internal IReadOnlyList<PlannedAmount> Replan(int year, DateOnly currentMonth, IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
        Store(PlanCalculator.Calculate(
            _changes,
            _yearlyChanges,
            _conditionalChanges,
            triggerMonths,
            _overrides,
            LineType == LineType.Event ? _eventAmounts : null,
            year,
            currentMonth,
            _seasonalVariations));

    /// <summary>
    /// Plans a payslip's net pay from the current month to December: each open month plans what the payslip's lines
    /// work out, with an override on top. A frozen month is never written. Only the budget calls this.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="netPayFor">What the payslip's lines work out for a month, from 1 to 12.</param>
    internal IReadOnlyList<PlannedAmount> ReplanNetPay(int year, DateOnly currentMonth, Func<int, Money> netPayFor)
    {
        List<PlannedMonth> months = [];
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            if (BudgetCalendar.StateOf(year, month, currentMonth) == BudgetMonthState.Frozen)
            {
                continue;
            }

            Money calculated = netPayFor(month);
            months.Add(new PlannedMonth(month, _overrides.Find(o => o.Month == month)?.Amount ?? calculated, calculated));
        }

        return Store(months);
    }

    private List<PlannedAmount> Store(IEnumerable<PlannedMonth> months)
    {
        List<PlannedAmount> written = [];
        foreach (PlannedMonth month in months)
        {
            PlannedAmount? planned = _plannedAmounts.Find(p => p.Month == month.Month);
            if (planned is null)
            {
                planned = new PlannedAmount(month.Month, month.Amount, month.CalculatedAmount);
                _plannedAmounts.Add(planned);
            }
            else
            {
                planned.Amount = month.Amount;
                planned.CalculatedAmount = month.CalculatedAmount;
            }

            written.Add(planned);
        }

        return written;
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation)
    {
        AuditStamp stamp = factory.CreateStamp();
        if (operation == AuditOperation.Create)
        {
            CreatedBy = stamp.ActorId;
            CreatedAt = stamp.Timestamp;
        }

        ModifiedBy = stamp.ActorId;
        ModifiedAt = stamp.Timestamp;
    }
}

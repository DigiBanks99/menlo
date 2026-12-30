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
    private readonly List<TriggeredPayer> _triggeredPayers = [];
    private readonly List<TriggeredRentalShare> _triggeredRentalShares = [];
    private readonly List<KeptPayer> _keptPayers = [];
    private readonly List<KeptRentalShare> _keptRentalShares = [];
    private readonly List<FoldedLineEffect> _foldedEffects = [];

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
        bool isTaxed,
        LineId? copiedFromLineId)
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
        IsTaxed = isTaxed;
        CopiedFromLineId = copiedFromLineId;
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
    /// Gets the rows of the line's triggered who-pays changes, one per payer. <see cref="TriggeredPayerChanges"/> groups
    /// them into whole splits.
    /// </summary>
    public IReadOnlyList<TriggeredPayer> TriggeredPayers => _triggeredPayers.AsReadOnly();

    /// <summary>
    /// Gets the line's triggered who-pays changes: whole splits that start in a trigger's month and move with the
    /// trigger, in the order they were added.
    /// </summary>
    public IReadOnlyList<TriggeredPayerChange> TriggeredPayerChanges =>
    [
        .. _triggeredPayers
            .GroupBy(row => row.ChangeId)
            .Select(group => new TriggeredPayerChange(
                group.Key,
                group.First().TriggerId,
                [.. group.OrderBy(row => row.UserId.Value).Select(row => new Payer(row.UserId, row.Percent))],
                group.First().Sequence))
            .OrderBy(change => change.Sequence)
    ];

    /// <summary>
    /// Gets the line's triggered rental shares: a rental unit's share that starts in a trigger's month and moves with
    /// the trigger. Only an expense line has any.
    /// </summary>
    public IReadOnlyList<TriggeredRentalShare> TriggeredRentalShares => _triggeredRentalShares.AsReadOnly();

    /// <summary>
    /// Gets the payers kept for months before the current month, which no change can alter.
    /// </summary>
    public IReadOnlyList<KeptPayer> KeptPayers => _keptPayers.AsReadOnly();

    /// <summary>
    /// Gets the rental shares kept for months before the current month, which no change can alter.
    /// </summary>
    public IReadOnlyList<KeptRentalShare> KeptRentalShares => _keptRentalShares.AsReadOnly();

    /// <summary>
    /// Gets what each trigger folded in at year copy did on the line. Only a line copied with a trigger that had happened
    /// has any.
    /// </summary>
    public IReadOnlyList<FoldedLineEffect> FoldedEffects => _foldedEffects.AsReadOnly();

    /// <summary>
    /// Gets what the line started from, with and without the triggers folded in at year copy, or <see langword="null"/>
    /// when no folded trigger touched it.
    /// </summary>
    public FoldedLineBase? FoldedBase { get; private set; }

    /// <summary>
    /// Gets whether any rental unit has a share of the line, by dated change or triggered.
    /// </summary>
    public bool HasRentalShares => _rentalShares.Count > 0 || _triggeredRentalShares.Count > 0;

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
    /// Gets whether the line, as a payslip's company contribution, is taxed: it is then part of the payslip's taxable
    /// income. On unless the member turns it off. It says nothing about any other line.
    /// </summary>
    public bool IsTaxed { get; private set; }

    /// <summary>
    /// Gets the rate of the line's percentage: from 0 to 100 with up to four decimals. <see langword="null"/> when the
    /// line plans typed amounts.
    /// </summary>
    public decimal? PercentageRate { get; private set; }

    /// <summary>
    /// Gets the line the percentage follows, or <see langword="null"/> when it follows a payslip's gross or the line
    /// has no percentage.
    /// </summary>
    public LineId? PercentageBaseLineId { get; private set; }

    /// <summary>
    /// Gets the payslip whose gross the percentage follows, or <see langword="null"/> when it follows a line or the
    /// line has no percentage.
    /// </summary>
    public PayslipId? PercentageBasePayslipId { get; private set; }

    /// <summary>
    /// Gets the line's percentage: the rate times what its base plans each month, so the line plans no typed amounts of
    /// its own. <see langword="null"/> when the line plans typed amounts.
    /// </summary>
    public Percentage? Percentage => PercentageRate is { } rate
        ? Percentage.Restore(
            rate,
            PercentageBaseLineId is { } lineId ? PercentageBase.OfLine(lineId) : PercentageBase.OfPayslip(PercentageBasePayslipId!.Value))
        : null;

    /// <summary>
    /// Gets whether the line follows inflation: year copy then raises it in January, in place of its own yearly changes. It
    /// changes nothing in this year. Off by default.
    /// </summary>
    public bool FollowsInflation { get; private set; }

    /// <summary>
    /// Gets the line of last year's budget this line was copied from, so a line can be followed across years, or
    /// <see langword="null"/> when it was added to this year's budget.
    /// </summary>
    public LineId? CopiedFromLineId { get; }

    private AuditInfo _audit;

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <summary>
    /// Gets who pays for the line in a month. A month kept from before the current month pays as it was planned.
    /// Otherwise it is the split of the latest change that starts at or before it, from the dated changes and the
    /// triggered ones (which start in their trigger's month). When a dated and a triggered change start in the same
    /// month the triggered one wins, and of two triggered ones the one added later wins. With no change started yet,
    /// the line's own payers pay.
    /// </summary>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="triggerMonths">The month each of the budget's triggers is expected in, from
    /// <see cref="Budget.TriggerMonths"/>. A change whose trigger isn't in it never starts.</param>
    public IReadOnlyList<Payer> PayersFor(int month, IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        List<Payer> kept = [.. _keptPayers.Where(k => k.Month == month).Select(k => new Payer(k.UserId, k.Percent))];
        if (kept.Count > 0)
        {
            return kept;
        }

        PayerStart? latest = PayerStarts(triggerMonths)
            .Where(start => start.Month <= month)
            .OrderByDescending(start => start.Month)
            .ThenByDescending(start => start.Tier)
            .ThenByDescending(start => start.Sequence)
            .FirstOrDefault();
        return latest?.Payers ?? Payers;
    }

    /// <summary>
    /// The splits that start in a month of the year, dated ones first in precedence order, then triggered ones.
    /// </summary>
    internal IEnumerable<PayerStart> PayerStarts(IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
        StartsOf(_payerChanges, TriggeredPayerChanges, triggerMonths);

    /// <summary>
    /// The month each split of some dated and triggered who-pays changes starts in.
    /// </summary>
    internal static IEnumerable<PayerStart> StartsOf(
        IEnumerable<PayerChange> datedChanges,
        IEnumerable<TriggeredPayerChange> triggeredChanges,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        foreach (IGrouping<int, PayerChange> dated in datedChanges.GroupBy(change => change.FromMonth))
        {
            yield return new PayerStart(dated.Key, DatedTier, 0, [.. dated.Select(change => new Payer(change.UserId, change.Percent))]);
        }

        foreach (TriggeredPayerChange triggered in triggeredChanges)
        {
            if (triggerMonths.TryGetValue(triggered.TriggerId, out int month))
            {
                yield return new PayerStart(month, TriggeredTier, triggered.Sequence, triggered.Payers);
            }
        }
    }

    internal const int DatedTier = 0;
    internal const int TriggeredTier = 1;

    internal sealed record PayerStart(int Month, int Tier, int Sequence, IReadOnlyList<Payer> Payers);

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
        PayslipKind? payslipKind = null,
        bool isTaxed = true)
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
            isTaxed: isTaxed,
            copiedFromLineId: null);
        line._payers.AddRange(payers);
        return line;
    }

    /// <summary>
    /// Makes next year's copy of this line, in next year's budget: the same line, under a new ID that points back at
    /// this one. Its baseline is this line's December baseline, with every dated change and yearly change applied, and
    /// the conditional changes of triggers that have happened folded in, from January. A line that follows inflation is
    /// raised from there, as each amount of an event line is, and its yearly changes stay behind. Any other line's are planned
    /// again at the same rate. The conditional changes of triggers still expected carry, following next year's
    /// copy of the trigger. Its seasonal variations are carried, in the same months at the same rate. All twelve months are planned, since next year is entirely open. Overrides and actuals stay
    /// behind. Only the budget calls this.
    /// </summary>
    /// <param name="budgetId">Next year's budget.</param>
    /// <param name="categoryId">Next year's copy of this line's category.</param>
    /// <param name="payslipId">Next year's copy of this line's payslip, when it is a payslip line.</param>
    /// <param name="triggers">What year copy decided about the triggers.</param>
    /// <param name="inflation">The inflation that counts on 1 January of next year, or <see langword="null"/> when there is
    /// no figure. It only counts for a line that follows inflation.</param>
    /// <param name="workedOut">Whether the home loan or a known tax works out the line.</param>
    internal Line CopyToNextYear(BudgetId budgetId, CategoryId categoryId, PayslipId? payslipId, TriggerCopy triggers, decimal? inflation, bool workedOut = false)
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
            isTaxed: IsTaxed,
            copiedFromLineId: Id)
        {
            FollowsInflation = FollowsInflation
        };
        copy._payers.AddRange(PayersFor(PlanCalculator.MonthsInYear, triggers.RealizedMonths).Select(payer => payer with { }));

        // An event line has no baseline: it keeps its amounts in their months, and plans R0 in every other
        if (LineType == LineType.Event)
        {
            copy._eventAmounts.AddRange(_eventAmounts.Select(e => FollowsInflation
                ? EventAmount.RaisedFrom(e.Month, InflationRise.Of(e.Amount, inflation))
                : new EventAmount(e.Month, e.Amount)));
            copy.RecordFolded(this, triggers, unfoldedBaseline: null, foldedBaseline: null);
            for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
            {
                Money planned = copy._eventAmounts.Find(e => e.Month == month)?.Amount ?? Money.Zero(PlanCalculator.Currency);
                copy._plannedAmounts.Add(new PlannedAmount(month, planned, planned));
            }

            return copy;
        }

        // A line worked out by a percentage, the home loan or a known tax plans no typed amounts: it starts from what it
        // plans in December, which is what it plans in next year if what works it out isn't copied, and carries no typed layers
        bool followed = workedOut || Percentage is not null;

        // A trigger that has happened is part of the baseline now; one still expected carries with its changes
        Money baseline = followed
            ? _plannedAmounts.Find(p => p.Month == PlanCalculator.MonthsInYear)?.CalculatedAmount ?? Money.Zero(PlanCalculator.Currency)
            : DecemberBaseline(triggers.Realized, triggers.Months);
        if (FollowsInflation)
        {
            InflationRise rise = InflationRise.Of(baseline, inflation);
            baseline = rise.From;
            copy._changes.Add(DatedChange.RaisedFrom(1, rise));
        }
        else
        {
            copy._changes.Add(new DatedChange(1, baseline));
        }

        copy.RecordFolded(
            this,
            triggers,
            followed ? baseline : PlanCalculator.BaselineFor(_changes, _yearlyChanges, [], triggers.Months, PlanCalculator.MonthsInYear),
            baseline);

        // A rental unit keeps the share it ends the year with
        foreach (RentalUnitId unit in _rentalShares.Select(share => share.RentalUnitId).Concat(_triggeredRentalShares.Select(share => share.RentalUnitId)).Distinct())
        {
            decimal ending = RentalShareFor(unit, PlanCalculator.MonthsInYear, triggers.RealizedMonths);
            if (ending > 0)
            {
                copy._rentalShares.Add(new RentalShare(unit, 1, ending));
            }
        }

        if (!followed)
        {
            if (!FollowsInflation)
            {
                copy._yearlyChanges.AddRange(_yearlyChanges.Select(yearly => yearly.CopyToNextYear()));
            }

            copy._conditionalChanges.AddRange(_conditionalChanges
                .Where(c => triggers.Carried.ContainsKey(c.TriggerId))
                .Select(c => c.CopyToNextYear(triggers.Carried[c.TriggerId].Id)));
        }

        // The who-pays changes and rental shares of triggers still expected carry too, following next year's copy of the
        // trigger and in the order they were added. Those of triggers that have happened are already in the base above.
        // Kept months belong to frozen months of this year, and next year has none, so they stay behind
        foreach (TriggeredPayerChange change in TriggeredPayerChanges.Where(c => triggers.Carried.ContainsKey(c.TriggerId)))
        {
            copy.AddTriggeredPayers(triggers.Carried[change.TriggerId].Id, change.Payers.Select(payer => payer with { }));
        }

        foreach (TriggeredRentalShare share in _triggeredRentalShares.Where(s => triggers.Carried.ContainsKey(s.TriggerId)).OrderBy(s => s.Sequence))
        {
            copy.AddTriggeredRentalShare(triggers.Carried[share.TriggerId].Id, share.RentalUnitId, share.Percent);
        }

        // A seasonal variation isn't part of the baseline, however it shapes December: it comes round again in its months
        if (!followed)
        {
            copy._seasonalVariations.AddRange(_seasonalVariations.Select(v => v.CopyToNextYear()));
        }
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

    // The baseline year copy starts from: December's, with the conditional changes of the triggers that have happened
    private Money DecemberBaseline(IReadOnlySet<TriggerId> happened, IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
        PlanCalculator.BaselineFor(
            _changes,
            _yearlyChanges,
            [.. _conditionalChanges.Where(c => happened.Contains(c.TriggerId))],
            triggerMonths,
            PlanCalculator.MonthsInYear);

    /// <summary>
    /// Chooses whether the line follows inflation. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal void FollowInflation(bool follows) => FollowsInflation = follows;

    /// <summary>
    /// What following inflation would do to the line at year copy, as <see cref="CopyToNextYear"/> does it.
    /// </summary>
    internal InflationPreview PreviewInflation(
        decimal? inflation,
        IReadOnlySet<TriggerId> happened,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        List<InflationRise> rises = LineType == LineType.Event
            ? [.. _eventAmounts.Select(e => InflationRise.Of(e.Amount, inflation))]
            : [InflationRise.Of(DecemberBaseline(happened, triggerMonths), inflation)];
        Money none = Money.Zero(PlanCalculator.Currency);

        return new InflationPreview(
            this,
            rises.Aggregate(none, (total, rise) => total.Add(rise.From).Value),
            rises.Aggregate(none, (total, rise) => total.Add(rise.Raised).Value));
    }

    /// <summary>
    /// What next year's copy of the line starts from, as the line is now, or <see langword="null"/> when no amount of the
    /// line was raised by inflation.
    /// </summary>
    /// <param name="triggerMonths">The month each of the budget's triggers is expected in.</param>
    internal RaisedLine? AsRaised(IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        Dictionary<int, Money> events = _eventAmounts.Where(e => e.Rise is not null).ToDictionary(e => e.Month, e => e.Amount);
        DatedChange? january = _changes.Find(change => change.Rise is not null);

        return january is null && events.Count == 0
            ? null
            : new RaisedLine(
                january?.Amount,
                january is null
                    ? null
                    : InflationRise.ToTheCent(PlanCalculator.BaselineFor(_changes, _yearlyChanges, [], triggerMonths, PlanCalculator.MonthsInYear)),
                events);
    }

    /// <summary>
    /// Raises what year copy raised by another percentage, from the amounts before the rise. Only the budget calls this.
    /// </summary>
    /// <param name="percent">The inflation, or <see langword="null"/> when there is no figure.</param>
    /// <returns>Whether anything was raised again.</returns>
    internal bool RaiseAgain(decimal? percent)
    {
        int raised = _changes.Count(change => change.RaiseAgain(percent)) + _eventAmounts.Count(e => e.RaiseAgain(percent));
        return raised > 0;
    }

    /// <summary>
    /// Starts the line again from what the line it was copied from now gives, after a correction there. It only moves an
    /// amount that year copy raised, and that came from the rise corrected there: what a household typed in either year
    /// stays. Only the budget calls this.
    /// </summary>
    /// <param name="before">What the line it was copied from gave before the correction.</param>
    /// <param name="after">What it gives now.</param>
    /// <param name="foldedMonths">The month of each folded trigger of this line's budget.</param>
    /// <returns>Whether anything moved.</returns>
    internal bool StartAgainFrom(RaisedLine before, RaisedLine after, IReadOnlyDictionary<FoldedTriggerId, int> foldedMonths)
    {
        bool moved = false;
        foreach (EventAmount planned in _eventAmounts)
        {
            if (before.Events.TryGetValue(planned.Month, out Money was)
                && planned.Rise?.From == was
                && after.Events[planned.Month] is var now
                && now != was)
            {
                planned.StartFrom(now);
                moved = true;
            }
        }

        if (_changes.Find(change => change.Rise is not null) is not { Rise: { } rise } january)
        {
            return moved;
        }

        // The December it was copied from, or January's amount when something else has changed that December since
        Money start = InflationRise.ToTheCent(FoldedBase?.UnfoldedBaseline ?? rise.From);
        Money? corrected = start == before.December ? after.December
            : start == before.January ? after.January
            : null;
        if (corrected is not { } unfolded || unfolded == start)
        {
            return moved;
        }

        // The triggers folded in at year copy are applied to it again
        Money from = unfolded;
        if (FoldedBase is { FoldedBaseline: { } folded } folding)
        {
            if (rise.From != folded)
            {
                return moved;
            }

            from = InflationRise.ToTheCent(BaselineWith(
                unfolded,
                [.. _foldedEffects.Where(e => foldedMonths.ContainsKey(e.FoldedTriggerId))],
                foldedMonths));
            folding.StartFrom(unfolded, from);
        }

        january.StartFrom(from);
        return true;
    }

    // Remembers what each trigger folded into this copy did on the line, and what the line started from with and without
    // them, so the folding can be undone exactly. A line no folded trigger touched records nothing. An event line has no
    // baseline, conditional changes or rental shares in next year: only who pays carries
    private void RecordFolded(Line source, TriggerCopy triggers, Money? unfoldedBaseline, Money? foldedBaseline)
    {
        bool isEvent = LineType == LineType.Event;
        foreach ((TriggerId trigger, FoldedTriggerId folded) in triggers.Folded)
        {
            FoldedLineEffect effect = new(folded);
            if (!isEvent)
            {
                for (int position = 0; position < source._conditionalChanges.Count; position++)
                {
                    ConditionalChange change = source._conditionalChanges[position];
                    if (change.TriggerId == trigger)
                    {
                        effect.Add(new FoldedConditionalChange(position, change.Percent, change.Amount));
                    }
                }

                foreach (TriggeredRentalShare share in source._triggeredRentalShares.Where(s => s.TriggerId == trigger))
                {
                    effect.Add(share);
                }
            }

            foreach (TriggeredPayerChange change in source.TriggeredPayerChanges.Where(c => c.TriggerId == trigger))
            {
                effect.Add(change);
            }

            if (!effect.IsEmpty)
            {
                _foldedEffects.Add(effect);
            }
        }

        if (_foldedEffects.Count == 0)
        {
            return;
        }

        FoldedLineBase folding = new(unfoldedBaseline, foldedBaseline, FollowsInflation);
        foreach (Payer payer in source.PayersFor(PlanCalculator.MonthsInYear, triggers.RealizedMonths))
        {
            folding.Add(new FoldedBasePayer(true, payer.UserId, payer.Percent));
        }

        foreach (Payer payer in source.PayersFor(PlanCalculator.MonthsInYear, new Dictionary<TriggerId, int>()))
        {
            folding.Add(new FoldedBasePayer(false, payer.UserId, payer.Percent));
        }

        if (!isEvent)
        {
            IReadOnlyDictionary<TriggerId, int> none = new Dictionary<TriggerId, int>();
            foreach (RentalUnitId unit in source._rentalShares.Select(s => s.RentalUnitId).Concat(source._triggeredRentalShares.Select(s => s.RentalUnitId)).Distinct())
            {
                folding.Add(new FoldedBaseShare(
                    unit,
                    source.RentalShareFor(unit, PlanCalculator.MonthsInYear, none),
                    source.RentalShareFor(unit, PlanCalculator.MonthsInYear, triggers.RealizedMonths)));
            }
        }

        FoldedBase = folding;
    }

    /// <summary>
    /// Puts back what one folded trigger did on this line: its conditional changes, triggered who-pays changes and
    /// triggered rental shares come back, following the trigger that has taken its place. Its part of the baseline, of
    /// who pays and of each rental unit's share is taken out of what year copy wrote, unless the household has changed
    /// it since, in which case that is left alone. Only the budget calls this.
    /// </summary>
    /// <param name="foldedTriggerId">The folded trigger being put back.</param>
    /// <param name="triggerId">The expected trigger that takes its place.</param>
    /// <param name="foldedMonths">The month of each folded trigger of the budget, the one being put back included.</param>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="before">The month each trigger is expected in before the trigger is put back.</param>
    /// <param name="after">The month each trigger is expected in once it is back.</param>
    /// <returns>Whether the line had something of the trigger to put back.</returns>
    internal bool Unfold(
        FoldedTriggerId foldedTriggerId,
        TriggerId triggerId,
        IReadOnlyDictionary<FoldedTriggerId, int> foldedMonths,
        int year,
        DateOnly currentMonth,
        IReadOnlyDictionary<TriggerId, int> before,
        IReadOnlyDictionary<TriggerId, int> after)
    {
        FoldedLineEffect? effect = _foldedEffects.Find(e => e.FoldedTriggerId == foldedTriggerId);
        if (effect is null)
        {
            return false;
        }

        FrozenMonths frozen = Freeze(year, currentMonth, before);
        List<FoldedLineEffect> remaining = [.. _foldedEffects.Where(e => e != effect && foldedMonths.ContainsKey(e.FoldedTriggerId))];
        FoldedLineBase? folding = FoldedBase;

        // The baseline year copy wrote is worked out again without this trigger, and raised again when the line followed
        // inflation. It only replaces the January baseline when the household hasn't changed that since
        Money? foldedBaseline = folding?.FoldedBaseline;
        if (folding is { UnfoldedBaseline: { } unfolded, FoldedBaseline: { } wasFolded })
        {
            Money recomputed = BaselineWith(unfolded, remaining, foldedMonths);
            foldedBaseline = recomputed;
            DatedChange? january = _changes.Find(change => change.Month == 1);
            if (effect.ConditionalChanges.Count > 0 && january is not null
                && (january.Rise is not null) == folding.FollowedInflation
                && (january.Rise?.From ?? january.Amount).Amount == wasFolded.Amount)
            {
                january.StartFrom(recomputed);
                foldedBaseline = january.Rise?.From ?? recomputed;
            }
        }

        // Who pays: the split year copy wrote is replaced only while the line still has it
        IReadOnlyList<Payer> foldedPayers = folding?.FoldedPayers ?? [];
        if (folding is not null && effect.PayerChanges.Count > 0)
        {
            IReadOnlyList<Payer> without = LatestPayers(remaining, foldedMonths) ?? folding.UnfoldedPayers;
            if (SamePayers(_payers, folding.FoldedPayers))
            {
                _payers.Clear();
                _payers.AddRange(without);
            }

            foldedPayers = without;
        }

        // Each rental unit the trigger shared is the same, unit by unit
        Dictionary<RentalUnitId, decimal> foldedShares = folding?.RentalShares.ToDictionary(s => s.RentalUnitId, s => s.FoldedPercent) ?? [];
        if (folding is not null)
        {
            foreach (FoldedBaseShare share in folding.RentalShares.Where(s => effect.RentalShares.Any(r => r.RentalUnitId == s.RentalUnitId)))
            {
                decimal without = LatestShare(share.RentalUnitId, remaining, foldedMonths) ?? share.UnfoldedPercent;
                decimal current = ShareIn(_rentalShares, [], new Dictionary<TriggerId, int>(), share.RentalUnitId, 1);
                if (current == share.FoldedPercent)
                {
                    _rentalShares.RemoveAll(r => r.RentalUnitId == share.RentalUnitId && r.FromMonth == 1);
                    if (without > 0)
                    {
                        _rentalShares.Add(new RentalShare(share.RentalUnitId, 1, without));
                    }
                }

                foldedShares[share.RentalUnitId] = without;
            }
        }

        // The trigger's effects come back as expected, in the order they had
        foreach (FoldedConditionalChange change in effect.ConditionalChanges)
        {
            _conditionalChanges.Insert(
                Math.Min(change.Position, _conditionalChanges.Count),
                new ConditionalChange(ConditionalChangeId.NewId(), triggerId, change.Percent, change.Amount));
        }

        foreach (FoldedPayerChange change in effect.PayerChanges.OrderBy(c => c.Sequence))
        {
            AddTriggeredPayers(triggerId, change.Payers);
        }

        foreach (FoldedRentalShare share in effect.RentalShares.OrderBy(s => s.Sequence))
        {
            AddTriggeredRentalShare(triggerId, share.RentalUnitId, share.Percent);
        }

        _foldedEffects.Remove(effect);
        if (folding is not null)
        {
            FoldedBase = remaining.Count == 0 ? null : Refolded(folding, foldedBaseline, foldedPayers, foldedShares);
        }

        KeepFrozen(frozen, after);

        return true;
    }

    // The line's baseline for a month: the unfolded baseline with the conditional changes of the triggers still folded
    // applied in the order of their months, clamped at R0 as the plan is
    private static Money BaselineWith(Money unfolded, IReadOnlyList<FoldedLineEffect> remaining, IReadOnlyDictionary<FoldedTriggerId, int> foldedMonths)
    {
        Money baseline = unfolded;
        foreach (FoldedConditionalChange change in remaining
                     .SelectMany(e => e.ConditionalChanges.Select(c => (Month: foldedMonths[e.FoldedTriggerId], Change: c)))
                     .OrderBy(c => c.Month)
                     .ThenBy(c => c.Change.Position)
                     .Select(c => c.Change))
        {
            baseline = new ConditionalChange(ConditionalChangeId.NewId(), default, change.Percent, change.Amount).Apply(baseline);
        }

        return baseline;
    }

    // The split of the folded trigger that wins in December: the latest month, and of two in one month the one added later
    private static IReadOnlyList<Payer>? LatestPayers(IReadOnlyList<FoldedLineEffect> remaining, IReadOnlyDictionary<FoldedTriggerId, int> foldedMonths) =>
        remaining
            .SelectMany(e => e.PayerChanges.Select(c => (Month: foldedMonths[e.FoldedTriggerId], Change: c)))
            .OrderByDescending(c => c.Month)
            .ThenByDescending(c => c.Change.Sequence)
            .Select(c => c.Change.Payers)
            .FirstOrDefault();

    private static decimal? LatestShare(RentalUnitId unit, IReadOnlyList<FoldedLineEffect> remaining, IReadOnlyDictionary<FoldedTriggerId, int> foldedMonths)
    {
        (int Month, int Sequence, decimal Percent)? latest = remaining
            .SelectMany(e => e.RentalShares.Where(s => s.RentalUnitId == unit).Select(s => (Month: foldedMonths[e.FoldedTriggerId], s.Sequence, s.Percent)))
            .OrderByDescending(s => s.Month)
            .ThenByDescending(s => s.Sequence)
            .Select(s => ((int, int, decimal)?)s)
            .FirstOrDefault();
        return latest?.Percent;
    }

    private static bool SamePayers(IReadOnlyList<Payer> a, IReadOnlyList<Payer> b) =>
        a.OrderBy(p => p.UserId.Value).SequenceEqual(b.OrderBy(p => p.UserId.Value));

    private static FoldedLineBase Refolded(
        FoldedLineBase folding,
        Money? foldedBaseline,
        IReadOnlyList<Payer> foldedPayers,
        IReadOnlyDictionary<RentalUnitId, decimal> foldedShares)
    {
        FoldedLineBase refolded = new(folding.UnfoldedBaseline, foldedBaseline, folding.FollowedInflation);
        foreach (Payer payer in foldedPayers)
        {
            refolded.Add(new FoldedBasePayer(true, payer.UserId, payer.Percent));
        }

        foreach (Payer payer in folding.UnfoldedPayers)
        {
            refolded.Add(new FoldedBasePayer(false, payer.UserId, payer.Percent));
        }

        foreach (FoldedBaseShare share in folding.RentalShares)
        {
            refolded.Add(new FoldedBaseShare(share.RentalUnitId, share.UnfoldedPercent, foldedShares[share.RentalUnitId]));
        }

        return refolded;
    }

    /// <summary>
    /// Sets or clears the percentage. A line with one is worked out, so it stops following inflation. Only the budget calls
    /// this, once it has checked its rules.
    /// </summary>
    internal void SetPercentage(Percentage? percentage)
    {
        FollowsInflation = FollowsInflation && percentage is null;
        PercentageRate = percentage?.Rate;
        PercentageBaseLineId = percentage?.Base.LineId;
        PercentageBasePayslipId = percentage?.Base.PayslipId;
    }

    /// <summary>
    /// Turns what the line has planned beneath any override into typed amounts, so that clearing its percentage leaves
    /// the plan where it is: the amounts of <see cref="TypedFrom"/>, and no yearly changes, conditional changes or
    /// seasonal variations left over to move them. Frozen months keep what they planned. Only the budget calls this,
    /// once it has checked its rules.
    /// </summary>
    /// <param name="firstOpenMonth">The first open month. After December there is nothing left to type.</param>
    internal void TypeOpenMonths(int firstOpenMonth)
    {
        if (firstOpenMonth > PlanCalculator.MonthsInYear)
        {
            return;
        }

        List<DatedChange> typed = [.. TypedFrom(firstOpenMonth).Where(change => change.Month >= firstOpenMonth)];
        _changes.RemoveAll(change => change.Month >= firstOpenMonth);
        _changes.AddRange(typed);
        _yearlyChanges.Clear();
        _conditionalChanges.Clear();
        _seasonalVariations.Clear();
    }

    /// <summary>
    /// Removes what was typed on the line from a month onwards, overrides included, before the home loan works it out.
    /// Its yearly changes, conditional changes and seasonal variations go as a whole. What it planned stays until it is
    /// recalculated. Only the budget calls this, once it has checked its rules.
    /// </summary>
    /// <param name="month">The first month the home loan plans; after December none is.</param>
    internal void ClearTypedFrom(int month)
    {
        _changes.RemoveAll(change => change.Month >= month);
        _overrides.RemoveAll(o => o.Month >= month);
        _yearlyChanges.Clear();
        _conditionalChanges.Clear();
        _seasonalVariations.Clear();
    }

    /// <summary>
    /// Takes away what the line was typed with from the first open month on: its dated changes from then, and its yearly
    /// changes, conditional changes and seasonal variations. Frozen months keep what they planned. Only the budget calls
    /// this, when the line starts to be worked out from a known tax.
    /// </summary>
    /// <param name="firstOpenMonth">The first open month. After December there is nothing left to take away.</param>
    internal void DropTypedChangesFrom(int firstOpenMonth)
    {
        if (firstOpenMonth > PlanCalculator.MonthsInYear)
        {
            return;
        }

        _changes.RemoveAll(change => change.Month >= firstOpenMonth);
        _yearlyChanges.Clear();
        _conditionalChanges.Clear();
        _seasonalVariations.Clear();
    }

    /// <summary>
    /// The dated changes the line has when what it planned beneath any override becomes typed amounts: its own before
    /// the first open month, then one for each run of equal months. Nothing on the line changes.
    /// </summary>
    /// <param name="firstOpenMonth">The first open month.</param>
    internal IReadOnlyList<DatedChange> TypedFrom(int firstOpenMonth)
    {
        List<DatedChange> typed = [.. _changes.Where(change => change.Month < firstOpenMonth)];
        Money? previous = null;
        for (int month = firstOpenMonth; month <= PlanCalculator.MonthsInYear; month++)
        {
            Money planned = _plannedAmounts.Find(p => p.Month == month)?.CalculatedAmount ?? Money.Zero(PlanCalculator.Currency);
            if (previous is null || previous.Value.Amount != planned.Amount)
            {
                typed.Add(new DatedChange(month, planned));
            }

            previous = planned;
        }

        return typed;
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
        PayslipKind? payslipKind = null,
        bool? isTaxed = null)
    {
        Name = name ?? Name;
        CategoryId = categoryId ?? CategoryId;
        LineType = lineType ?? LineType;
        CanBeCut = canBeCut ?? CanBeCut;
        IsTaxed = isTaxed ?? IsTaxed;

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
            existing.Type(amount);
        }
    }

    /// <summary>
    /// Gets the percentage of the line that belongs to a rental unit in a month. A month kept from before the current
    /// month carries what it was planned with. Otherwise it is the latest share of the unit that starts at or before
    /// the month, dated or triggered (a triggered one starts in its trigger's month); a triggered share wins over a
    /// dated one that starts in the same month, and of two triggered ones the one added later wins. With none
    /// started yet it is 0.
    /// </summary>
    /// <param name="rentalUnitId">The rental unit.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="triggerMonths">The month each of the budget's triggers is expected in, from
    /// <see cref="Budget.TriggerMonths"/>. A share whose trigger isn't in it never starts.</param>
    public decimal RentalShareFor(RentalUnitId rentalUnitId, int month, IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
        _keptRentalShares.Find(kept => kept.RentalUnitId == rentalUnitId && kept.Month == month)?.Percent
        ?? ShareIn(_rentalShares, _triggeredRentalShares, triggerMonths, rentalUnitId, month);

    /// <summary>
    /// Gets each rental unit's share of the line in a month, as <see cref="RentalShareFor"/> does, with these dated
    /// shares in place of the line's own, as a proposal would leave them.
    /// </summary>
    internal IReadOnlyList<RentalUnitShare> RentalSharesIn(
        int month,
        IReadOnlyList<RentalShare> dated,
        IReadOnlyList<TriggeredRentalShare> triggered,
        IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
    [
        .. dated.Select(share => share.RentalUnitId)
            .Concat(triggered.Select(share => share.RentalUnitId))
            .Concat(KnownUnits())
            .Distinct()
            .Select(unit => new RentalUnitShare(
                unit,
                _keptRentalShares.Find(kept => kept.RentalUnitId == unit && kept.Month == month)?.Percent
                    ?? ShareIn(dated, triggered, triggerMonths, unit, month)))
            .Where(share => share.Percent != 0m)
    ];

    internal static decimal ShareIn(
        IEnumerable<RentalShare> dated,
        IEnumerable<TriggeredRentalShare> triggered,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        RentalUnitId rentalUnitId,
        int month)
    {
        IEnumerable<(int Month, int Tier, int Sequence, decimal Percent)> starts = dated
            .Where(share => share.RentalUnitId == rentalUnitId && share.FromMonth <= month)
            .Select(share => (share.FromMonth, DatedTier, 0, share.Percent))
            .Concat(triggered
                .Where(share => share.RentalUnitId == rentalUnitId
                    && triggerMonths.TryGetValue(share.TriggerId, out int from)
                    && from <= month)
                .Select(share => (triggerMonths[share.TriggerId], TriggeredTier, share.Sequence, share.Percent)));

        return starts
            .OrderByDescending(start => start.Month)
            .ThenByDescending(start => start.Tier)
            .ThenByDescending(start => start.Sequence)
            .Select(start => start.Percent)
            .FirstOrDefault();
    }

    /// <summary>
    /// Whether the line's rental units carry 100 percent or less of it in every month from a month to December, with
    /// the shares given.
    /// </summary>
    internal static bool Fits(
        IReadOnlyList<RentalShare> dated,
        IReadOnlyList<TriggeredRentalShare> triggered,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        int fromMonth)
    {
        List<RentalUnitId> units = [.. dated.Select(share => share.RentalUnitId).Concat(triggered.Select(share => share.RentalUnitId)).Distinct()];
        for (int month = fromMonth; month <= PlanCalculator.MonthsInYear; month++)
        {
            if (units.Sum(unit => ShareIn(dated, triggered, triggerMonths, unit, month)) > RentalShare.MaxPercent)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether setting a rental unit's share would still leave the line's rental units with 100 percent or less of it
    /// in every month from that month to December, triggered shares included.
    /// </summary>
    internal bool RentalSharesFit(RentalUnitId rentalUnitId, int fromMonth, decimal percent, IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        List<RentalShare> after = [.. _rentalShares.Where(share => share.RentalUnitId != rentalUnitId || share.FromMonth != fromMonth)];
        after.Add(new RentalShare(rentalUnitId, fromMonth, percent));

        return Fits(after, _triggeredRentalShares, triggerMonths, fromMonth);
    }

    /// <summary>
    /// Whether adding a triggered share would still leave the line's rental units with 100 percent or less of it in
    /// every month from a month to December.
    /// </summary>
    internal bool TriggeredRentalShareFits(
        TriggerId triggerId,
        RentalUnitId rentalUnitId,
        decimal percent,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        int fromMonth) =>
        Fits(
            _rentalShares,
            [.. _triggeredRentalShares, new TriggeredRentalShare(TriggeredRentalShareId.NewId(), triggerId, rentalUnitId, percent, NextShareSequence())],
            triggerMonths,
            fromMonth);

    /// <summary>
    /// Whether the line's rental units would still carry 100 percent or less of it in every month from a month to
    /// December if the triggers were in other months.
    /// </summary>
    internal bool RentalSharesFitWhen(IReadOnlyDictionary<TriggerId, int> triggerMonths, int fromMonth) =>
        Fits(_rentalShares, _triggeredRentalShares, triggerMonths, fromMonth);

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
    /// Whether any of the line's effects follow a trigger: a conditional change, a triggered who-pays change or a
    /// triggered rental share.
    /// </summary>
    internal bool HasEffectsOf(TriggerId triggerId) =>
        _conditionalChanges.Exists(c => c.TriggerId == triggerId)
        || _triggeredPayers.Exists(p => p.TriggerId == triggerId)
        || _triggeredRentalShares.Exists(s => s.TriggerId == triggerId);

    /// <summary>
    /// Adds a triggered who-pays change. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal TriggeredPayerChange AddTriggeredPayers(TriggerId triggerId, IEnumerable<Payer> payers)
    {
        TriggeredPayerChangeId id = TriggeredPayerChangeId.NewId();
        int sequence = (_triggeredPayers.Count == 0 ? 0 : _triggeredPayers.Max(p => p.Sequence)) + 1;
        _triggeredPayers.AddRange(payers.Select(payer => new TriggeredPayer(id, triggerId, payer.UserId, payer.Percent, sequence)));
        return TriggeredPayerChanges.Single(change => change.Id == id);
    }

    /// <summary>
    /// Removes a triggered who-pays change. Only the budget calls this.
    /// </summary>
    /// <returns>Whether the line had it.</returns>
    internal bool RemoveTriggeredPayers(TriggeredPayerChangeId id) => _triggeredPayers.RemoveAll(p => p.ChangeId == id) > 0;

    /// <summary>
    /// Adds a triggered rental share. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal TriggeredRentalShare AddTriggeredRentalShare(TriggerId triggerId, RentalUnitId rentalUnitId, decimal percent)
    {
        TriggeredRentalShare share = new(TriggeredRentalShareId.NewId(), triggerId, rentalUnitId, percent, NextShareSequence());
        _triggeredRentalShares.Add(share);
        return share;
    }

    /// <summary>
    /// Removes a triggered rental share. Only the budget calls this.
    /// </summary>
    /// <returns>Whether the line had it.</returns>
    internal bool RemoveTriggeredRentalShare(TriggeredRentalShareId id) => _triggeredRentalShares.RemoveAll(s => s.Id == id) > 0;

    private int NextShareSequence() => (_triggeredRentalShares.Count == 0 ? 0 : _triggeredRentalShares.Max(s => s.Sequence)) + 1;

    /// <summary>
    /// Takes note of who paid and each unit's share in every month before the current month, as they stand now. A
    /// change to the line's triggers or effects follows with <see cref="KeepFrozen"/>, so those months keep what they
    /// were planned with.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="triggerMonths">The month each trigger is expected in, as it is now.</param>
    internal FrozenMonths Freeze(int year, DateOnly currentMonth, IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        List<int> months = [.. Enumerable.Range(1, PlanCalculator.MonthsInYear)
            .Where(month => BudgetCalendar.StateOf(year, month, currentMonth) == BudgetMonthState.Frozen)];
        Dictionary<RentalUnitId, Dictionary<int, decimal>> shares = [];
        foreach (RentalUnitId unit in KnownUnits())
        {
            shares[unit] = months.ToDictionary(month => month, month => RentalShareFor(unit, month, triggerMonths));
        }

        return new FrozenMonths(months, months.ToDictionary(month => month, month => PayersFor(month, triggerMonths)), shares);
    }

    /// <summary>
    /// Keeps the months noted by <see cref="Freeze"/> as they were: where a change has altered who paid or a unit's
    /// share in one of them, the old value is kept for that month alone.
    /// </summary>
    /// <param name="frozen">The months, as they were before the change.</param>
    /// <param name="triggerMonths">The month each trigger is expected in, after the change.</param>
    internal void KeepFrozen(FrozenMonths frozen, IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        foreach (int month in frozen.Months)
        {
            IReadOnlyList<Payer> before = frozen.Payers[month];
            IReadOnlyList<Payer> now = PayersFor(month, triggerMonths);
            if (before.Count != now.Count || before.Any(b => !now.Contains(b)))
            {
                _keptPayers.RemoveAll(k => k.Month == month);
                _keptPayers.AddRange(before.Select(payer => new KeptPayer(month, payer.UserId, payer.Percent)));
            }
        }

        foreach (RentalUnitId unit in frozen.Shares.Keys.Concat(KnownUnits()).Distinct().ToList())
        {
            foreach (int month in frozen.Months)
            {
                decimal before = frozen.Shares.TryGetValue(unit, out Dictionary<int, decimal>? known) ? known[month] : 0m;
                if (RentalShareFor(unit, month, triggerMonths) != before)
                {
                    _keptRentalShares.RemoveAll(k => k.RentalUnitId == unit && k.Month == month);
                    _keptRentalShares.Add(new KeptRentalShare(unit, month, before));
                }
            }
        }
    }

    private IEnumerable<RentalUnitId> KnownUnits() => _rentalShares.Select(s => s.RentalUnitId)
        .Concat(_triggeredRentalShares.Select(s => s.RentalUnitId))
        .Concat(_keptRentalShares.Select(s => s.RentalUnitId))
        .Distinct()
        .ToList();

    /// <summary>
    /// Who paid and each rental unit's share in the months before the current month, as noted by <see cref="Freeze"/>.
    /// </summary>
    internal sealed record FrozenMonths(
        IReadOnlyList<int> Months,
        IReadOnlyDictionary<int, IReadOnlyList<Payer>> Payers,
        IReadOnlyDictionary<RentalUnitId, Dictionary<int, decimal>> Shares);

    /// <summary>
    /// Adds a yearly change. The line stops following inflation: it has one or the other. Only the budget calls this, once
    /// it has checked its rules.
    /// </summary>
    internal YearlyChange AddYearlyChange(YearlyChangeId id, int fromMonth, decimal? percent, Money? amount)
    {
        YearlyChange yearly = new(id, fromMonth, percent, amount);
        _yearlyChanges.Add(yearly);
        FollowsInflation = false;
        return yearly;
    }

    /// <summary>
    /// Adds a seasonal variation. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal SeasonalVariation AddSeasonalVariation(SeasonalVariationId id, IEnumerable<int> months, int appliesFromMonth, decimal? percent, Money? amount)
    {
        SeasonalVariation variation = new(id, [.. months], appliesFromMonth, percent, amount);
        _seasonalVariations.Add(variation);
        return variation;
    }

    /// <summary>
    /// Whether the line has the change a removal names.
    /// </summary>
    public bool Has(RemovedChange change) => change.Kind switch
    {
        ProposalChangeKind.Override => _overrides.Exists(o => o.Month == change.Month),
        ProposalChangeKind.EventAmount => _eventAmounts.Exists(e => e.Month == change.Month),
        ProposalChangeKind.YearlyChange => _yearlyChanges.Exists(y => y.Id.Value == change.Id),
        ProposalChangeKind.SeasonalVariation => _seasonalVariations.Exists(v => v.Id.Value == change.Id),
        ProposalChangeKind.ConditionalChange => _conditionalChanges.Exists(c => c.Id.Value == change.Id),
        ProposalChangeKind.TriggeredPayers => _triggeredPayers.Exists(p => p.ChangeId.Value == change.Id),
        ProposalChangeKind.TriggeredRentalShare => _triggeredRentalShares.Exists(s => s.Id.Value == change.Id),
        _ => false
    };

    /// <summary>
    /// Removes the change a committed removal names. Only the budget calls this.
    /// </summary>
    internal void Remove(RemovedChange change)
    {
        switch (change.Kind)
        {
            case ProposalChangeKind.Override:
                RemoveOverride(change.Month!.Value);
                break;
            case ProposalChangeKind.EventAmount:
                RemoveEventAmount(change.Month!.Value);
                break;
            case ProposalChangeKind.YearlyChange:
                RemoveYearlyChange(new YearlyChangeId(change.Id!.Value));
                break;
            case ProposalChangeKind.SeasonalVariation:
                RemoveSeasonalVariation(new SeasonalVariationId(change.Id!.Value));
                break;
            case ProposalChangeKind.ConditionalChange:
                RemoveConditionalChange(new ConditionalChangeId(change.Id!.Value));
                break;
            case ProposalChangeKind.TriggeredPayers:
                RemoveTriggeredPayers(new TriggeredPayerChangeId(change.Id!.Value));
                break;
            case ProposalChangeKind.TriggeredRentalShare:
                RemoveTriggeredRentalShare(new TriggeredRentalShareId(change.Id!.Value));
                break;
        }
    }

    /// <summary>
    /// What a removal of one of this line's changes names on next year's copy of the line, or <see langword="null"/>
    /// when year copy doesn't carry it: an override never is, and neither is a change whose trigger has happened. Copies are in the order of what they copy, so each is found by its place. Only the budget calls this,
    /// on a copy just made.
    /// </summary>
    /// <param name="change">What the removal names on this line.</param>
    /// <param name="copy">Next year's copy of this line.</param>
    /// <param name="carriedTriggers">The triggers year copy carries, with next year's copy of each.</param>
    internal RemovedChange? RemovedOn(RemovedChange change, Line copy, IReadOnlyDictionary<TriggerId, TriggerId> carriedTriggers)
    {
        Guid? CopyOf(IEnumerable<Guid> own, IEnumerable<Guid> copies) =>
            own.Zip(copies).Where(pair => pair.First == change.Id).Select(pair => (Guid?)pair.Second).FirstOrDefault();

        if (change.Kind == ProposalChangeKind.EventAmount)
        {
            return copy.Has(change) ? change : null;
        }

        Guid? id = change.Kind switch
        {
            ProposalChangeKind.YearlyChange => CopyOf(_yearlyChanges.Select(y => y.Id.Value), copy._yearlyChanges.Select(y => y.Id.Value)),
            ProposalChangeKind.SeasonalVariation => CopyOf(_seasonalVariations.Select(v => v.Id.Value), copy._seasonalVariations.Select(v => v.Id.Value)),
            ProposalChangeKind.ConditionalChange => CopyOf(
                _conditionalChanges.Where(c => carriedTriggers.ContainsKey(c.TriggerId)).Select(c => c.Id.Value),
                copy._conditionalChanges.Select(c => c.Id.Value)),
            ProposalChangeKind.TriggeredPayers => CopyOf(
                TriggeredPayerChanges.Where(c => carriedTriggers.ContainsKey(c.TriggerId)).Select(c => c.Id.Value),
                copy.TriggeredPayerChanges.Select(c => c.Id.Value)),
            ProposalChangeKind.TriggeredRentalShare => CopyOf(
                _triggeredRentalShares.Where(s => carriedTriggers.ContainsKey(s.TriggerId)).OrderBy(s => s.Sequence).Select(s => s.Id.Value),
                copy._triggeredRentalShares.OrderBy(s => s.Sequence).Select(s => s.Id.Value)),
            _ => null
        };

        return id is { } copied ? RemovedChange.WithId(change.Kind, copied) : null;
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
            existing.Type(amount);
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
    /// Plans a line whose amounts are worked out, from a payslip, a known tax, a percentage or the home loan, from the current month to
    /// December: each open month plans what is worked out, with an override on top. A frozen month is never written. Only the budget calls this.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="calculatedFor">What is worked out for a month, from 1 to 12.</param>
    internal IReadOnlyList<PlannedAmount> ReplanCalculated(int year, DateOnly currentMonth, Func<int, Money> calculatedFor)
    {
        List<PlannedMonth> months = [];
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            if (BudgetCalendar.StateOf(year, month, currentMonth) == BudgetMonthState.Frozen)
            {
                continue;
            }

            Money calculated = calculatedFor(month);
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
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

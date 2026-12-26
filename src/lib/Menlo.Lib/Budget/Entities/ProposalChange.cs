using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// One change staged into a proposal: a dated change, an event line amount, an override of one month, a
/// yearly change, a seasonal variation, a conditional change, a who-pays change, a rental share, a
/// percentage or a new line. It has the same shape as the change it becomes in the plan, and does nothing to the plan until its proposal is committed. A proposal is only changed through its budget, so a change is only made there.
/// </summary>
public sealed class ProposalChange : IEntity<ProposalChangeId>, IAuditable
{
    private readonly List<Payer> _payers = [];
    private List<int>? _months;

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private ProposalChange(ProposalChangeId id, ProposalId proposalId, ProposalChangeKind kind)
    {
        Id = id;
        ProposalId = proposalId;
        Kind = kind;
    }

    /// <summary>
    /// Gets the unique identifier for this change.
    /// </summary>
    public ProposalChangeId Id { get; }

    /// <summary>
    /// Gets the ID of the proposal this change is staged in.
    /// </summary>
    public ProposalId ProposalId { get; }

    /// <summary>
    /// Gets what kind of change this is.
    /// </summary>
    public ProposalChangeKind Kind { get; }

    /// <summary>
    /// Gets where the change comes in the proposal: the first one staged is 1, and a change keeps its place when it
    /// is replaced or others are taken out.
    /// </summary>
    public int Position { get; private set; }

    /// <summary>
    /// Gets the line the change is to: a line of the budget, or a new line staged in the same proposal. It is empty
    /// for a new line, which is the line other changes name.
    /// </summary>
    public LineId? LineId { get; private set; }

    /// <summary>
    /// Gets the month, from 1 to 12, a dated change, a yearly change, a who-pays change or a rental share starts
    /// in, or an event amount or an override is planned in. It is empty for the other kinds.
    /// </summary>
    public int? Month { get; private set; }

    /// <summary>
    /// Gets the months, each from 1 to 12, a seasonal variation shapes, earliest first. It is empty for the other kinds.
    /// </summary>
    public IReadOnlyList<int>? Months => _months?.AsReadOnly();

    /// <summary>
    /// Gets the amount of a dated change, an event amount or an override, or the amount a yearly change, a seasonal
    /// variation or a conditional change rises by. It is empty for a percentage and for a new line.
    /// </summary>
    public Money? Amount { get; private set; }

    /// <summary>
    /// Gets the trigger a conditional change follows. It is empty for the other kinds.
    /// </summary>
    public TriggerId? TriggerId { get; private set; }

    /// <summary>
    /// Gets the percentage a yearly change, a seasonal variation or a conditional change rises by, or falls by when
    /// negative, or the share of the line a rental unit carries. It is empty for an amount and for the other kinds.
    /// </summary>
    public decimal? Percent { get; private set; }

    /// <summary>
    /// Gets the category a new line sits in. It is empty for the other kinds.
    /// </summary>
    public CategoryId? CategoryId { get; private set; }

    /// <summary>
    /// Gets a new line's name. It is empty for the other kinds.
    /// </summary>
    public string? LineName { get; private set; }

    /// <summary>
    /// Gets whether a new line is income or an expense. It is empty for the other kinds.
    /// </summary>
    public LineDirection? Direction { get; private set; }

    /// <summary>
    /// Gets a new line's type. It is empty for the other kinds.
    /// </summary>
    public LineType? LineType { get; private set; }

    /// <summary>
    /// Gets whether the agent may suggest cutting a new line.
    /// </summary>
    public bool CanBeCut { get; private set; }

    /// <summary>
    /// Gets the members who pay for a new line, or who pay for a line from a who-pays change's month, with the share
    /// each pays. It is empty for the other kinds.
    /// </summary>
    public IReadOnlyList<Payer> Payers => _payers.AsReadOnly();

    /// <summary>
    /// Gets the kind of beneficiary a new line is for. It is empty for the other kinds.
    /// </summary>
    public BeneficiaryKind? BeneficiaryKind { get; private set; }

    /// <summary>
    /// Gets the member a new line is for, when its beneficiary is a member.
    /// </summary>
    public UserId? BeneficiaryMemberId { get; private set; }

    /// <summary>
    /// Gets the beneficiary tag a new line is for, when its beneficiary is a tag.
    /// </summary>
    public BeneficiaryTagId? BeneficiaryTagId { get; private set; }

    /// <summary>
    /// Gets who a new line is for. It is empty for the other kinds.
    /// </summary>
    public Beneficiary? Beneficiary => BeneficiaryKind is { } kind
        ? Beneficiary.From(kind, BeneficiaryMemberId, BeneficiaryTagId)
        : null;

    /// <summary>
    /// Gets the line ID other changes in the proposal use to name a new line: the change's own ID. It is empty for
    /// the other kinds.
    /// </summary>
    public LineId? NewLineId => Kind == ProposalChangeKind.NewLine ? new LineId(Id.Value) : null;

    /// <summary>
    /// Gets the rental unit a rental share belongs to. It is empty for the other kinds.
    /// </summary>
    public RentalUnitId? RentalUnitId { get; private set; }

    /// <summary>
    /// Gets the rate of a percentage the line would plan each month, from 0 to 100. It is empty for a change that clears
    /// the line's percentage and for the other kinds.
    /// </summary>
    public decimal? PercentageRate { get; private set; }

    /// <summary>
    /// Gets the line a percentage follows: a line of the budget, or a new line staged in the same proposal.
    /// </summary>
    public LineId? PercentageBaseLineId { get; private set; }

    /// <summary>
    /// Gets the payslip whose gross pay a percentage follows.
    /// </summary>
    public PayslipId? PercentageBasePayslipId { get; private set; }

    /// <summary>
    /// Gets the percentage of its base the line would plan each month. It is empty for a change that clears the line's
    /// percentage and for the other kinds.
    /// </summary>
    public Percentage? Percentage => PercentageRate is { } rate
        ? Percentage.Restore(
            rate,
            PercentageBaseLineId is { } lineId ? PercentageBase.OfLine(lineId) : PercentageBase.OfPayslip(PercentageBasePayslipId!.Value))
        : null;

    /// <summary>
    /// Gets what about its line the change changes. Changes to different aspects of a line never clash with each other.
    /// </summary>
    public ProposalChangeAspect Aspect => Kind switch
    {
        ProposalChangeKind.PayersChange => ProposalChangeAspect.Payers,
        ProposalChangeKind.RentalShareChange => ProposalChangeAspect.RentalShares,
        _ => ProposalChangeAspect.Amounts
    };

    /// <summary>
    /// Gets the line the change is about: a line it names, or the new line it is.
    /// </summary>
    public LineId? Target => NewLineId ?? LineId;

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
    /// Stages a baseline amount from a month onwards. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange DatedChange(ProposalId proposalId, LineId lineId, int month, Money amount) =>
        new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.DatedChange)
        {
            LineId = lineId,
            Month = month,
            Amount = amount
        };

    /// <summary>
    /// Stages an event line's amount in a month. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange EventAmount(ProposalId proposalId, LineId lineId, int month, Money amount) =>
        new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.EventAmount)
        {
            LineId = lineId,
            Month = month,
            Amount = amount
        };

    /// <summary>
    /// Stages an override of one month of a line. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange Override(ProposalId proposalId, LineId lineId, int month, Money amount) =>
        new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.Override)
        {
            LineId = lineId,
            Month = month,
            Amount = amount
        };

    /// <summary>
    /// Stages a rise or fall from a month onwards, every year. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange YearlyChange(ProposalId proposalId, LineId lineId, int month, decimal? percent, Money? amount) =>
        new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.YearlyChange)
        {
            LineId = lineId,
            Month = month,
            Percent = percent,
            Amount = amount
        };

    /// <summary>
    /// Stages a rise or fall in the same months every year. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange SeasonalVariation(
        ProposalId proposalId,
        LineId lineId,
        IEnumerable<int> months,
        decimal? percent,
        Money? amount) =>
        new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.SeasonalVariation)
        {
            LineId = lineId,
            _months = [.. months.Order()],
            Percent = percent,
            Amount = amount
        };

    /// <summary>
    /// Stages a change that starts in a trigger's month. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange ConditionalChange(
        ProposalId proposalId,
        LineId lineId,
        TriggerId triggerId,
        decimal? percent,
        Money? amount) =>
        new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.ConditionalChange)
        {
            LineId = lineId,
            TriggerId = triggerId,
            Percent = percent,
            Amount = amount
        };

    /// <summary>
    /// Stages a new line. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange NewLine(
        ProposalId proposalId,
        CategoryId categoryId,
        string name,
        LineDirection direction,
        LineType lineType,
        bool canBeCut,
        IEnumerable<Payer> payers,
        Beneficiary beneficiary)
    {
        ProposalChange change = new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.NewLine)
        {
            CategoryId = categoryId,
            LineName = name,
            Direction = direction,
            LineType = lineType,
            CanBeCut = canBeCut,
            BeneficiaryKind = beneficiary.Kind,
            BeneficiaryMemberId = beneficiary.MemberId,
            BeneficiaryTagId = beneficiary.TagId
        };
        change._payers.AddRange(payers);
        return change;
    }

    /// <summary>
    /// Stages who pays for a line from a month onwards. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange PayersChange(ProposalId proposalId, LineId lineId, int month, IEnumerable<Payer> payers)
    {
        ProposalChange change = new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.PayersChange)
        {
            LineId = lineId,
            Month = month
        };
        change._payers.AddRange(payers);
        return change;
    }

    /// <summary>
    /// Stages a rental unit's share of a line from a month onwards. Only the budget calls this, once it has checked its
    /// rules.
    /// </summary>
    internal static ProposalChange RentalShareChange(
        ProposalId proposalId,
        LineId lineId,
        RentalUnitId rentalUnitId,
        int month,
        decimal percent) =>
        new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.RentalShareChange)
        {
            LineId = lineId,
            RentalUnitId = rentalUnitId,
            Month = month,
            Percent = percent
        };

    /// <summary>
    /// Stages a line's percentage of a base, or, when it is <see langword="null"/>, clears it. Only the budget calls
    /// this, once it has checked its rules.
    /// </summary>
    internal static ProposalChange PercentageChange(ProposalId proposalId, LineId lineId, Percentage? percentage)
    {
        ProposalChange change = new(ProposalChangeId.NewId(), proposalId, ProposalChangeKind.PercentageChange) { LineId = lineId };
        change.ReplacePercentage(percentage);
        return change;
    }

    /// <summary>
    /// The open months the change changes its line in, earliest first: a dated change from its month, or the first
    /// open month when it was staged earlier, as a commit starts it; an event amount or an override in its month; a yearly
    /// change from its month; a seasonal variation in its own months; a conditional change from its trigger's month,
    /// a who-pays change or a rental share from its month, and a percentage in every open month. A new line changes no line of the plan, so it has none. A frozen month is never
    /// changed, so it is never among them.
    /// </summary>
    /// <param name="firstOpenMonth">The first open month, from <see cref="BudgetCalendar.FirstOpenMonth"/>.</param>
    /// <param name="triggerMonths">The month each trigger of the budget is expected in.</param>
    public IReadOnlyList<int> MonthsChanged(int firstOpenMonth, IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        if (_months is not null)
        {
            return [.. _months.Where(month => month >= firstOpenMonth)];
        }

        int? from = Kind switch
        {
            ProposalChangeKind.DatedChange or ProposalChangeKind.EventAmount or ProposalChangeKind.Override
                or ProposalChangeKind.YearlyChange or ProposalChangeKind.PayersChange or ProposalChangeKind.RentalShareChange => Month,
            ProposalChangeKind.PercentageChange => firstOpenMonth,
            ProposalChangeKind.ConditionalChange when TriggerId is { } trigger && triggerMonths.TryGetValue(trigger, out int m) => m,
            _ => null
        };
        if (from is not { } start)
        {
            return [];
        }

        int first = Math.Max(start, firstOpenMonth);
        int last = Kind is ProposalChangeKind.EventAmount or ProposalChangeKind.Override ? start : PlanCalculator.MonthsInYear;

        return first > last ? [] : [.. Enumerable.Range(first, last - first + 1)];
    }

    /// <summary>
    /// Gives the change its place in its proposal. Only the proposal calls this.
    /// </summary>
    internal void Place(int position) => Position = position;

    /// <summary>
    /// Replaces the amount of a change that has one, such as the same line's dated change in the same month. Only the
    /// budget calls this.
    /// </summary>
    internal void ReplaceAmount(Money amount) => Amount = amount;

    /// <summary>
    /// Replaces the percentage of a rental share, such as the same line's and unit's in the same month. Only the budget
    /// calls this.
    /// </summary>
    internal void ReplacePercent(decimal percent) => Percent = percent;

    /// <summary>
    /// Replaces the percentage of a line, or clears it. Only the budget calls this.
    /// </summary>
    internal void ReplacePercentage(Percentage? percentage)
    {
        PercentageRate = percentage?.Rate;
        PercentageBaseLineId = percentage?.Base.LineId;
        PercentageBasePayslipId = percentage?.Base.PayslipId;
    }

    /// <summary>
    /// Replaces the payers of a who-pays change, such as the same line's change in the same month. Only the budget
    /// calls this.
    /// </summary>
    internal void ReplacePayers(IEnumerable<Payer> payers)
    {
        _payers.Clear();
        _payers.AddRange(payers);
    }

    /// <summary>
    /// Makes the same change in another proposal of next year's budget, naming next year's copy of its line or
    /// trigger. Only the budget calls this.
    /// </summary>
    /// <param name="proposalId">Next year's copy of the proposal.</param>
    /// <param name="lineId">Next year's copy of the line the change names, when it names one.</param>
    /// <param name="triggerId">Next year's copy of the trigger the change follows, when it follows one.</param>
    /// <param name="categoryId">Next year's copy of the category a new line sits in, when it is one.</param>
    /// <param name="newId">The ID of the copy, which a new line's copy is known by.</param>
    /// <param name="percentage">The percentage of next year's copy of its base, when it is one.</param>
    internal ProposalChange CopyToNextYear(
        ProposalId proposalId,
        LineId? lineId,
        TriggerId? triggerId,
        CategoryId? categoryId,
        ProposalChangeId newId,
        Percentage? percentage = null)
    {
        ProposalChange copy = new(newId, proposalId, Kind)
        {
            LineId = lineId,
            Month = Month,
            _months = _months?.ToList(),
            Amount = Amount,
            TriggerId = triggerId,
            Percent = Percent,
            RentalUnitId = RentalUnitId,
            CategoryId = categoryId,
            LineName = LineName,
            Direction = Direction,
            LineType = LineType,
            CanBeCut = CanBeCut,
            BeneficiaryKind = BeneficiaryKind,
            BeneficiaryMemberId = BeneficiaryMemberId,
            BeneficiaryTagId = BeneficiaryTagId
        };
        copy._payers.AddRange(_payers.Select(payer => payer with { }));
        copy.ReplacePercentage(percentage);
        return copy;
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

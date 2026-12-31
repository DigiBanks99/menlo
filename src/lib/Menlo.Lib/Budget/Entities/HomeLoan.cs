using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The household's home loan in a budget: what is owed, for how long and at which rates, and the lines it is planned on.
/// It works out its interest and capital lines. A budget has at most one, and it is only changed through the budget.
/// </summary>
public sealed class HomeLoan : IEntity<HomeLoanId>, IAuditable
{
    /// <summary>The most months that can be left.</summary>
    public const int MaxMonthsLeft = 480;

    private readonly List<HomeLoanRate> _rates = [];
    private readonly List<HomeLoanWithdrawal> _withdrawals = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private HomeLoan(
        HomeLoanId id,
        BudgetId budgetId,
        Money owed,
        DateOnly owedAtEndOf,
        int monthsLeft,
        LineId interestLineId,
        LineId capitalLineId,
        LineId? extraPaymentsLineId,
        LineId? homeownersInsuranceLineId,
        LineId? bondInsuranceLineId,
        LineId? monthlyFeeLineId,
        bool isCarriedOver)
    {
        Id = id;
        BudgetId = budgetId;
        Owed = owed;
        OwedAtEndOf = owedAtEndOf;
        MonthsLeft = monthsLeft;
        InterestLineId = interestLineId;
        CapitalLineId = capitalLineId;
        ExtraPaymentsLineId = extraPaymentsLineId;
        HomeownersInsuranceLineId = homeownersInsuranceLineId;
        BondInsuranceLineId = bondInsuranceLineId;
        MonthlyFeeLineId = monthlyFeeLineId;
        IsCarriedOver = isCarriedOver;
    }

    /// <summary>
    /// Gets the unique identifier for this home loan.
    /// </summary>
    public HomeLoanId Id { get; }

    /// <summary>
    /// Gets the ID of the budget this home loan belongs to.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets what is owed at the end of <see cref="OwedAtEndOf"/>.
    /// </summary>
    public Money Owed { get; private set; }

    /// <summary>
    /// Gets the month at the end of which <see cref="Owed"/> is owed, as its first day.
    /// </summary>
    public DateOnly OwedAtEndOf { get; }

    /// <summary>
    /// Gets the first month the loan is worked out for, as its first day: the one after <see cref="OwedAtEndOf"/>.
    /// </summary>
    public DateOnly FirstMonth => OwedAtEndOf.AddMonths(1);

    /// <summary>
    /// Gets the months left after <see cref="OwedAtEndOf"/>.
    /// </summary>
    public int MonthsLeft { get; private set; }

    /// <summary>
    /// Gets the interest rates the loan uses, in the order of their dates.
    /// </summary>
    public IReadOnlyList<HomeLoanRate> Rates => [.. _rates.OrderBy(rate => rate.CountsFrom)];

    /// <summary>
    /// Gets what was withdrawn, in the order of the dates.
    /// </summary>
    public IReadOnlyList<HomeLoanWithdrawal> Withdrawals => [.. _withdrawals.OrderBy(withdrawal => withdrawal.Date)];

    /// <summary>
    /// Gets what is recorded on the loan's lines. Payments are stored outside the budget, so whoever loads the budget reads
    /// them into it with <see cref="Budget.ReadHomeLoanPayments"/>.
    /// </summary>
    public HomeLoanPayments Payments { get; internal set; } = HomeLoanPayments.None;

    /// <summary>Gets the line for the interest, which the loan works out.</summary>
    public LineId InterestLineId { get; }

    /// <summary>Gets the line for the capital, which the loan works out.</summary>
    public LineId CapitalLineId { get; }

    /// <summary>Gets the line for extra payments, if there is one.</summary>
    public LineId? ExtraPaymentsLineId { get; }

    /// <summary>Gets the line for the homeowner's insurance, if there is one.</summary>
    public LineId? HomeownersInsuranceLineId { get; }

    /// <summary>Gets the line for the bond insurance, if there is one.</summary>
    public LineId? BondInsuranceLineId { get; }

    /// <summary>Gets the line for the bank's monthly fee, if there is one.</summary>
    public LineId? MonthlyFeeLineId { get; }

    /// <summary>
    /// Gets whether year copy made this loan, so it starts with what last year's loan owes at the end of December and moves
    /// with it. One that was set up in this budget starts with what was typed.
    /// </summary>
    public bool IsCarriedOver { get; }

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
    /// Makes a home loan for a budget. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static HomeLoan Create(
        BudgetId budgetId,
        Money owed,
        DateOnly owedAtEndOf,
        int monthsLeft,
        IEnumerable<HomeLoanRate> rates,
        IReadOnlyDictionary<HomeLoanLineKind, LineId> lines,
        bool isCarriedOver = false)
    {
        LineId? LineFor(HomeLoanLineKind kind) => lines.TryGetValue(kind, out LineId line) ? line : null;

        HomeLoan loan = new(
            id: HomeLoanId.NewId(),
            budgetId: budgetId,
            owed: owed,
            owedAtEndOf: owedAtEndOf,
            monthsLeft: monthsLeft,
            interestLineId: lines[HomeLoanLineKind.Interest],
            capitalLineId: lines[HomeLoanLineKind.Capital],
            extraPaymentsLineId: LineFor(HomeLoanLineKind.ExtraPayments),
            homeownersInsuranceLineId: LineFor(HomeLoanLineKind.HomeownersInsurance),
            bondInsuranceLineId: LineFor(HomeLoanLineKind.BondInsurance),
            monthlyFeeLineId: LineFor(HomeLoanLineKind.MonthlyFee),
            isCarriedOver: isCarriedOver);
        loan._rates.AddRange(rates);

        return loan;
    }

    /// <summary>
    /// Gets the line for one of the things the loan pays, or <see langword="null"/> when it has none.
    /// </summary>
    /// <param name="kind">What the line is for.</param>
    public LineId? LineFor(HomeLoanLineKind kind) => kind switch
    {
        HomeLoanLineKind.Interest => InterestLineId,
        HomeLoanLineKind.Capital => CapitalLineId,
        HomeLoanLineKind.ExtraPayments => ExtraPaymentsLineId,
        HomeLoanLineKind.HomeownersInsurance => HomeownersInsuranceLineId,
        HomeLoanLineKind.BondInsurance => BondInsuranceLineId,
        HomeLoanLineKind.MonthlyFee => MonthlyFeeLineId,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The home loan has no such line.")
    };

    /// <summary>
    /// Starts the loan again from what last year's loan owes at the end of December. Only the budget calls this.
    /// </summary>
    /// <param name="owed">What is owed.</param>
    /// <param name="monthsLeft">The months left.</param>
    /// <param name="rates">The interest rates to use from now on, or <see langword="null"/> to keep those it has.</param>
    /// <returns>Whether anything changed.</returns>
    internal bool Restart(Money owed, int monthsLeft, IReadOnlyList<HomeLoanRate>? rates)
    {
        bool sameRates = rates is null
            || rates.Select(rate => (rate.CountsFrom, rate.Percent)).SequenceEqual(Rates.Select(rate => (rate.CountsFrom, rate.Percent)));
        if (owed == Owed && monthsLeft == MonthsLeft && sameRates)
        {
            return false;
        }

        Owed = owed;
        MonthsLeft = monthsLeft;
        if (!sameRates)
        {
            _rates.Clear();
            _rates.AddRange(rates!);
        }

        return true;
    }

    internal void Withdraw(HomeLoanWithdrawal withdrawal) => _withdrawals.Add(withdrawal);

    internal bool TakeBack(HomeLoanWithdrawalId withdrawalId) => _withdrawals.RemoveAll(withdrawal => withdrawal.Id == withdrawalId) > 0;

    /// <summary>
    /// Whether a payment on a line changes what is owed: one on its interest, its capital or its extra payments.
    /// </summary>
    /// <param name="lineId">The line.</param>
    public bool CountsPaymentsOn(LineId lineId) => WorksOut(lineId) || lineId == ExtraPaymentsLineId;

    /// <summary>
    /// Whether the loan works out what a line plans: its interest and its capital.
    /// </summary>
    /// <param name="lineId">The line.</param>
    public bool WorksOut(LineId lineId) => lineId == InterestLineId || lineId == CapitalLineId;

    /// <summary>
    /// Whether the loan works out what a line plans in a month: its interest and its capital, from its first month.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, as its first day.</param>
    public bool WorksOut(LineId lineId, DateOnly month) => WorksOut(lineId) && month >= FirstMonth;

    /// <summary>
    /// What the loan uses a line for.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <returns>What it is for, or <see langword="null"/> when it isn't one of the loan's.</returns>
    public HomeLoanLineKind? KindOf(LineId lineId) =>
        lineId == InterestLineId ? HomeLoanLineKind.Interest
        : lineId == CapitalLineId ? HomeLoanLineKind.Capital
        : lineId == ExtraPaymentsLineId ? HomeLoanLineKind.ExtraPayments
        : lineId == HomeownersInsuranceLineId ? HomeLoanLineKind.HomeownersInsurance
        : lineId == BondInsuranceLineId ? HomeLoanLineKind.BondInsurance
        : lineId == MonthlyFeeLineId ? HomeLoanLineKind.MonthlyFee
        : null;

    /// <summary>
    /// Whether a line is one of the loan's, worked out or not.
    /// </summary>
    /// <param name="lineId">The line.</param>
    public bool Uses(LineId lineId) => KindOf(lineId) is not null;

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

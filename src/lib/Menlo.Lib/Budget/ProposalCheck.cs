using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Budget;

/// <summary>
/// What a candidate does to the plan.
/// </summary>
public enum CandidateKind
{
    /// <summary>Moves a line's plan to what is being paid.</summary>
    Follow = 0,

    /// <summary>Plans a line lower from a month onwards.</summary>
    Cut = 1,

    /// <summary>Plans a line at nothing for some months, then back to what it planned.</summary>
    Pause = 2,

    /// <summary>Changes who pays for a line, and each one's share, from a month onwards.</summary>
    WhoPays = 3,

    /// <summary>Moves some of one member's share of a line to another member from a month onwards.</summary>
    MoveMoney = 4
}

/// <summary>
/// Why the check refused a candidate.
/// </summary>
public enum RefusalReason
{
    /// <summary>The budget has no such line.</summary>
    UnknownLine = 0,

    /// <summary>A month isn't a month of the year, or a pause doesn't end after it starts.</summary>
    UnknownMonth = 1,

    /// <summary>An amount is below zero.</summary>
    InvalidAmount = 2,

    /// <summary>The line is income.</summary>
    IncomeLine = 3,

    /// <summary>The line is part of a payslip, or is a payslip's net pay.</summary>
    PayslipLine = 4,

    /// <summary>The line takes a rental share.</summary>
    RentalShareLine = 5,

    /// <summary>The line is a utility recovery line.</summary>
    UtilityRecoveryLine = 6,

    /// <summary>The candidate changes a month that is over.</summary>
    FrozenMonth = 7,

    /// <summary>The line is an event line, which plans its own amounts in chosen months.</summary>
    EventLine = 8,

    /// <summary>The line isn't marked can be cut.</summary>
    NotMarkedCanBeCut = 9,

    /// <summary>Every net is already at zero or above, so nothing needs cutting.</summary>
    NoNetBelowZero = 10,

    /// <summary>The candidate doesn't lower the plan, so it isn't a cut, or it doesn't change the plan at all.</summary>
    NothingToChange = 11,

    /// <summary>The candidate changes a line in a month an accepted candidate already changes.</summary>
    ClashesWithCandidate = 12,

    /// <summary>The pass has already accepted <see cref="ProposalCheck.MaxCandidates"/> candidates.</summary>
    TooManyCandidates = 13,

    /// <summary>The candidate has no reason, or one that is too long.</summary>
    ReasonRequired = 14,

    /// <summary>A member named isn't one of the household's members.</summary>
    UnknownMember = 15,

    /// <summary>The payers aren't a valid split: none, a repeat, a share outside 1 to 100, or shares that don't add up to 100.</summary>
    InvalidPayers = 16,

    /// <summary>The payers weren't read from a lookup of the line's payers in this run.</summary>
    PayersNotLookedUp = 17,

    /// <summary>A follow has no level to plan: nothing is recorded for the line in a completed month, or what is being paid is below zero.</summary>
    NothingBeingPaid = 18
}

/// <summary>
/// A payer and their whole-percentage share of a line.
/// </summary>
/// <param name="MemberId">The member.</param>
/// <param name="Name">The member's name.</param>
/// <param name="Percent">Their share, from 1 to 100.</param>
public sealed record PayerOutcome(UserId MemberId, string Name, int Percent);

/// <summary>
/// Why a candidate was refused, in words the agent can correct itself from.
/// </summary>
/// <param name="Reason">The reason, for code to act on.</param>
/// <param name="Message">What is wrong and what would work.</param>
public sealed record CandidateRefusal(RefusalReason Reason, string Message);

/// <summary>
/// One dated change a candidate makes: a line's plan from a month onwards.
/// </summary>
/// <param name="Month">The month, from 1 to 12, it starts in.</param>
/// <param name="Amount">What the line plans from then.</param>
public sealed record CandidateStep(int Month, Money Amount);

/// <summary>
/// How the line a candidate changes stands before and after it.
/// </summary>
/// <param name="LineId">The line.</param>
/// <param name="LineName">The line's name.</param>
/// <param name="MonthStart">The first month the candidate changes, which the bands are judged in.</param>
/// <param name="PlannedBefore">What the line plans in that month before the candidate.</param>
/// <param name="PlannedAfter">What it plans in that month after.</param>
/// <param name="BandBefore">What is being paid, judged against the plan before.</param>
/// <param name="BandAfter">What is being paid, judged against the plan after.</param>
public sealed record LineOutcome(
    LineId LineId,
    string LineName,
    int MonthStart,
    decimal PlannedBefore,
    decimal PlannedAfter,
    VarianceBand BandBefore,
    VarianceBand BandAfter);

/// <summary>
/// A net as a candidate leaves it.
/// </summary>
/// <param name="MemberId">The member whose net it is, or <see langword="null"/> for the household's.</param>
/// <param name="Name">The member's name, or Household.</param>
/// <param name="Planned">The net planned in each month, January first.</param>
/// <param name="FirstNegativeMonth">The first open month the net is below zero in, or <see langword="null"/> when it
/// stays at zero or above.</param>
public sealed record NetOutcome(UserId? MemberId, string Name, IReadOnlyList<decimal> Planned, int? FirstNegativeMonth);

/// <summary>
/// A candidate the check accepted, with what the plan looks like with it. Every figure comes from the preview.
/// </summary>
/// <param name="Number">Which candidate of the pass it is, from 1.</param>
/// <param name="Kind">What it does.</param>
/// <param name="Steps">The dated changes it makes.</param>
/// <param name="Reason">Why it is suggested.</param>
/// <param name="Line">How its line stands.</param>
/// <param name="Nets">Every member's net and the household's, with every accepted candidate so far applied.</param>
/// <param name="PayersBefore">Who pays the line in the month it starts, before the candidate, for a candidate that changes
/// who pays; otherwise <see langword="null"/>.</param>
/// <param name="PayersAfter">Who pays the line from then, for a candidate that changes who pays; otherwise
/// <see langword="null"/>.</param>
public sealed record CheckedCandidate(
    int Number,
    CandidateKind Kind,
    IReadOnlyList<CandidateStep> Steps,
    string Reason,
    LineOutcome Line,
    IReadOnlyList<NetOutcome> Nets,
    IReadOnlyList<PayerOutcome>? PayersBefore = null,
    IReadOnlyList<PayerOutcome>? PayersAfter = null)
{
    /// <summary>Gets whether every net is at zero or above with this candidate and the ones accepted before it.</summary>
    public bool KeepsEveryNetAboveZero => Nets.All(n => n.FirstNegativeMonth is null);
}

/// <summary>
/// Pass 4, the check: the rules a proposal agent's candidates must pass. It refuses a candidate that breaks a hard limit,
/// a cut on a line that can't be cut or when no net is below zero, a change of who pays unless the shares add up to 100
/// among household members, a clash with a candidate it accepted before, and a
/// fourth candidate. An accepted candidate is applied to the plan preview, and the bands and nets come from it: the model
/// never does arithmetic. One check holds the candidates of one problem and changes nothing in the budget.
/// </summary>
public sealed class ProposalCheck
{
    /// <summary>The most candidates a pass can have accepted.</summary>
    public const int MaxCandidates = 3;

    private const string HouseholdName = "Household";

    private readonly Budget.Entities.Budget _budget;
    private readonly DateOnly _currentMonth;
    private readonly MemberActuals _actuals;
    private readonly IReadOnlyList<KeyValuePair<UserId, string>> _members;
    private readonly int _firstOpenMonth;
    private readonly List<Proposal> _proposals = [];
    private readonly List<CheckedCandidate> _accepted = [];

    /// <summary>
    /// Starts a check of one problem.
    /// </summary>
    /// <param name="budget">The budget. It isn't changed.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="actuals">What the year's payments add up to, by member.</param>
    /// <param name="members">The members, by name, whose nets are worked out.</param>
    public ProposalCheck(
        Budget.Entities.Budget budget,
        DateOnly currentMonth,
        MemberActuals actuals,
        IReadOnlyDictionary<UserId, string> members)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(actuals);
        ArgumentNullException.ThrowIfNull(members);
        _budget = budget;
        _currentMonth = currentMonth;
        _actuals = actuals;
        _members = [.. members.OrderBy(m => m.Value, StringComparer.OrdinalIgnoreCase)];
        _firstOpenMonth = BudgetCalendar.FirstOpenMonth(budget.Year, currentMonth);
    }

    /// <summary>Gets the candidates accepted so far, in the order they were accepted.</summary>
    public IReadOnlyList<CheckedCandidate> Accepted => _accepted.AsReadOnly();

    /// <summary>
    /// Checks a follow: the line plans what it is being paid from a month onwards. Code sets the amount from
    /// <c>Budget.RecentLevel</c>, never the caller, so a follow never plans a line below what it is being paid.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="fromMonth">The month, from 1 to 12, the amount starts in.</param>
    /// <param name="reason">Why, with the figures behind it.</param>
    /// <returns>The accepted candidate, or why it is refused.</returns>
    public Result<CheckedCandidate, CandidateRefusal> Follow(LineId lineId, int fromMonth, string? reason) =>
        Check(CandidateKind.Follow, lineId, fromMonth, null, null, reason);

    /// <summary>
    /// Checks a cut: the line plans a lower amount from a month onwards.
    /// </summary>
    /// <param name="lineId">The line, which must be marked can be cut.</param>
    /// <param name="fromMonth">The month, from 1 to 12, the lower amount starts in.</param>
    /// <param name="amount">What the line plans from then, below what it plans in that month.</param>
    /// <param name="reason">Why, with the figures behind it.</param>
    /// <returns>The accepted candidate, or why it is refused.</returns>
    public Result<CheckedCandidate, CandidateRefusal> Cut(LineId lineId, int fromMonth, Money amount, string? reason) =>
        Check(CandidateKind.Cut, lineId, fromMonth, null, amount, reason);

    /// <summary>
    /// Checks a pause: the line plans nothing from a month, and goes back to what it planned in the month it resumes.
    /// </summary>
    /// <param name="lineId">The line, which must be marked can be cut.</param>
    /// <param name="fromMonth">The month, from 1 to 12, the line stops being planned in.</param>
    /// <param name="resumeMonth">The month, after <paramref name="fromMonth"/> and at most 12, it is planned again in.</param>
    /// <param name="reason">Why, with the figures behind it.</param>
    /// <returns>The accepted candidate, or why it is refused.</returns>
    public Result<CheckedCandidate, CandidateRefusal> Pause(LineId lineId, int fromMonth, int resumeMonth, string? reason) =>
        Check(CandidateKind.Pause, lineId, fromMonth, resumeMonth, Money.Zero(PlanCalculator.Currency), reason);

    /// <summary>
    /// Gets the members the check knows, by name: the household's members, who can pay.
    /// </summary>
    public IReadOnlyDictionary<UserId, string> Members => _members.ToDictionary(m => m.Key, m => m.Value);

    /// <summary>
    /// Checks a change of who pays: the line has these payers and shares from a month onwards. Planned amounts don't
    /// change. It is refused unless the shares are whole percentages that add up to 100 and every payer is a member.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="fromMonth">The month, from 1 to 12, the split starts in.</param>
    /// <param name="payers">The new payers and their shares.</param>
    /// <param name="reason">Why, with the figures behind it.</param>
    /// <returns>The accepted candidate, or why it is refused.</returns>
    public Result<CheckedCandidate, CandidateRefusal> ChangePayers(LineId lineId, int fromMonth, IReadOnlyList<Payer> payers, string? reason)
    {
        ArgumentNullException.ThrowIfNull(payers);
        return CheckPayers(CandidateKind.WhoPays, lineId, fromMonth, reason, _ => Result.Success<IReadOnlyList<Payer>, CandidateRefusal>(payers));
    }

    /// <summary>
    /// Checks moving money between members: part of one payer's share of a line goes to another member from a month
    /// onwards, who may not be a payer yet. The check works out the new split, so the model does no arithmetic.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="fromMonth">The month, from 1 to 12, the new split starts in.</param>
    /// <param name="giver">The member who pays less, who must pay the line in that month.</param>
    /// <param name="taker">The member who pays more.</param>
    /// <param name="percent">How many percentage points move, from 1 to the giver's share.</param>
    /// <param name="reason">Why, with the figures behind it.</param>
    /// <returns>The accepted candidate, or why it is refused.</returns>
    public Result<CheckedCandidate, CandidateRefusal> MoveMoney(LineId lineId, int fromMonth, UserId giver, UserId taker, int percent, string? reason) =>
        CheckPayers(CandidateKind.MoveMoney, lineId, fromMonth, reason, current => Move(current, giver, taker, percent));

    private Result<CheckedCandidate, CandidateRefusal> CheckPayers(
        CandidateKind kind,
        LineId lineId,
        int fromMonth,
        string? reason,
        Func<IReadOnlyList<Payer>, Result<IReadOnlyList<Payer>, CandidateRefusal>> split)
    {
        if (_accepted.Count >= MaxCandidates)
        {
            return Refuse(RefusalReason.TooManyCandidates, $"Only {MaxCandidates} suggestions are kept for a problem, and you have them. Stop here.");
        }

        string? trimmedReason = reason?.Trim();
        if (string.IsNullOrEmpty(trimmedReason) || trimmedReason.Length > Proposal.MaxReasonLength)
        {
            return Refuse(RefusalReason.ReasonRequired, $"Every suggestion needs a reason of at most {Proposal.MaxReasonLength} characters.");
        }

        Line? line = _budget.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null)
        {
            return Refuse(RefusalReason.UnknownLine, "The budget has no such line.");
        }

        if (RefuseMonths(fromMonth, null) is { } monthRefusal)
        {
            return monthRefusal;
        }

        if (HardLimit(line, false) is { } limit)
        {
            return limit;
        }

        IReadOnlyList<Payer> current = PayersIn(_proposals, line, fromMonth);
        Result<IReadOnlyList<Payer>, CandidateRefusal> proposed = split(current);
        if (proposed.IsFailure)
        {
            return proposed.Error;
        }

        IReadOnlyList<Payer> payers = proposed.Value;
        if (Entities.Budget.PayersProblem(payers) is { } problem)
        {
            return Refuse(RefusalReason.InvalidPayers, problem);
        }

        if (payers.FirstOrDefault(p => _members.All(m => m.Key != p.UserId)) is not null)
        {
            return Refuse(RefusalReason.UnknownMember, "Every payer has to be a member of the household.");
        }

        if (Same(current, payers))
        {
            return Refuse(RefusalReason.NothingToChange, $"{line.Name} is already paid like that from {MonthName(fromMonth)}.");
        }

        Proposal candidate = Proposal.Create(_budget.Id, $"Candidate {_accepted.Count + 1}");
        candidate.Stage(ProposalChange.PayersChange(candidate.Id, lineId, fromMonth, payers));

        decimal planned = PlannedIn(_proposals, line, fromMonth);
        return Accept(kind, line, candidate, [], trimmedReason, fromMonth, planned, planned, Named(current), Named(payers));
    }

    private static Result<IReadOnlyList<Payer>, CandidateRefusal> Move(IReadOnlyList<Payer> current, UserId giver, UserId taker, int percent)
    {
        if (giver == taker)
        {
            return Refuse<IReadOnlyList<Payer>>(RefusalReason.NothingToChange, "Money moves between two different members.");
        }

        Payer? giving = current.FirstOrDefault(p => p.UserId == giver);
        if (giving is null)
        {
            return Refuse<IReadOnlyList<Payer>>(RefusalReason.InvalidPayers, "The member giving up a share has to pay the line in that month.");
        }

        if (percent < 1 || percent > giving.Percent)
        {
            return Refuse<IReadOnlyList<Payer>>(RefusalReason.InvalidPayers, $"Move from 1 to {giving.Percent} percentage points, the share the giver pays.");
        }

        List<Payer> moved = [];
        foreach (Payer payer in current)
        {
            int share = payer.Percent + (payer.UserId == taker ? percent : 0) - (payer.UserId == giver ? percent : 0);
            if (share > 0)
            {
                moved.Add(new Payer(payer.UserId, share));
            }
        }

        if (current.All(p => p.UserId != taker))
        {
            moved.Add(new Payer(taker, percent));
        }

        return Result.Success<IReadOnlyList<Payer>, CandidateRefusal>(moved);
    }

    private static bool Same(IReadOnlyList<Payer> a, IReadOnlyList<Payer> b) =>
        a.Count == b.Count && a.All(x => b.Any(y => y.UserId == x.UserId && y.Percent == x.Percent));

    private IReadOnlyList<PayerOutcome> Named(IEnumerable<Payer> payers) =>
        [.. payers.Select(p => new PayerOutcome(p.UserId, _members.FirstOrDefault(m => m.Key == p.UserId).Value ?? p.UserId.Value.ToString(), p.Percent))];

    private IReadOnlyList<Payer> PayersIn(IReadOnlyList<Proposal> proposals, Line line, int month)
    {
        PlanPreview? preview = proposals.Count == 0 ? null : _budget.Preview(proposals, _currentMonth).Value;
        PreviewedLine? previewed = preview?.Lines.FirstOrDefault(l => l.Id == line.Id && !l.IsNew);

        return previewed is { Payers.Count: > 0 } ? previewed.Payers[month - 1].Payers : line.PayersFor(month);
    }

    private Result<CheckedCandidate, CandidateRefusal> Accept(
        CandidateKind kind,
        Line line,
        Proposal candidate,
        IReadOnlyList<CandidateStep> steps,
        string reason,
        int fromMonth,
        decimal plannedBefore,
        decimal? plannedAfterKnown,
        IReadOnlyList<PayerOutcome>? payersBefore,
        IReadOnlyList<PayerOutcome>? payersAfter)
    {
        List<Proposal> with = [.. _proposals, candidate];
        Result<PlanPreview, BudgetError> previewed = _budget.Preview(with, _currentMonth);
        if (previewed.IsFailure)
        {
            return Refuse(RefusalReason.UnknownLine, previewed.Error.Message);
        }

        PreviewedProposal outcome = previewed.Value.Proposals[^1];
        if (outcome.Conflict is { } conflict)
        {
            string months = string.Join(", ", conflict.Months.Select(MonthName));
            return Refuse(
                RefusalReason.ClashesWithCandidate,
                $"{conflict.ProposalName} already changes {conflict.LineName} in {months}. Choose another line or other months.");
        }

        decimal plannedAfter = plannedAfterKnown ?? PlannedIn(with, line, fromMonth, previewed.Value);
        if (plannedAfterKnown is null && plannedAfter == plannedBefore)
        {
            return Refuse(RefusalReason.NothingToChange, $"{line.Name} would still plan {Rand(plannedBefore)} in {MonthName(fromMonth)}, because something in that month overrides the change.");
        }

        _proposals.Add(candidate);
        CheckedCandidate accepted = new(
            _accepted.Count + 1,
            kind,
            steps,
            reason,
            new LineOutcome(
                line.Id,
                line.Name,
                fromMonth,
                plannedBefore,
                plannedAfter,
                Band(line, plannedBefore),
                Band(line, plannedAfter)),
            Nets(_proposals, previewed.Value),
            payersBefore,
            payersAfter);
        _accepted.Add(accepted);

        return accepted;
    }

    private Result<CheckedCandidate, CandidateRefusal> Check(
        CandidateKind kind,
        LineId lineId,
        int fromMonth,
        int? resumeMonth,
        Money? requested,
        string? reason)
    {
        if (_accepted.Count >= MaxCandidates)
        {
            return Refuse(RefusalReason.TooManyCandidates, $"Only {MaxCandidates} suggestions are kept for a problem, and you have them. Stop here.");
        }

        string? trimmedReason = reason?.Trim();
        if (string.IsNullOrEmpty(trimmedReason) || trimmedReason.Length > Proposal.MaxReasonLength)
        {
            return Refuse(RefusalReason.ReasonRequired, $"Every suggestion needs a reason of at most {Proposal.MaxReasonLength} characters.");
        }

        Line? line = _budget.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null)
        {
            return Refuse(RefusalReason.UnknownLine, "The budget has no such line.");
        }

        if (RefuseMonths(fromMonth, resumeMonth) is { } monthRefusal)
        {
            return monthRefusal;
        }

        if (requested is { Amount: < 0 })
        {
            return Refuse(RefusalReason.InvalidAmount, "An amount can't be below zero.");
        }

        if (HardLimit(line, true) is { } limit)
        {
            return limit;
        }

        // A follow plans what the line is being paid, set by code and never by the caller
        Money amount;
        if (requested is { } given)
        {
            amount = given;
        }
        else
        {
            decimal? level = _budget.RecentLevel(line, SuggestionTrigger.VariableOverTrend, _actuals.Household, _currentMonth);
            if (level is null or < 0)
            {
                return Refuse(RefusalReason.NothingBeingPaid, $"{line.Name} has no recorded payments in a completed month to follow.");
            }

            amount = Money.Create(level.Value, PlanCalculator.Currency).Value;
        }

        List<NetOutcome> before = Nets(_proposals);
        if (kind != CandidateKind.Follow)
        {
            if (!line.CanBeCut)
            {
                return Refuse(RefusalReason.NotMarkedCanBeCut, $"{line.Name} isn't marked can be cut, so it can't be cut or paused.");
            }

            if (before.All(n => n.FirstNegativeMonth is null))
            {
                return Refuse(RefusalReason.NoNetBelowZero, "Every net is at zero or above, and a surplus alone never causes a cut.");
            }
        }

        decimal plannedBefore = PlannedIn(_proposals, line, fromMonth);
        if (kind == CandidateKind.Cut && amount.Amount >= plannedBefore)
        {
            return Refuse(RefusalReason.NothingToChange, $"{line.Name} plans {Rand(plannedBefore)} in {MonthName(fromMonth)}, and a cut plans less.");
        }

        if (kind == CandidateKind.Follow && amount.Amount == plannedBefore)
        {
            return Refuse(RefusalReason.NothingToChange, $"{line.Name} already plans {Rand(plannedBefore)} in {MonthName(fromMonth)}.");
        }

        if (kind == CandidateKind.Pause && plannedBefore == 0m)
        {
            return Refuse(RefusalReason.NothingToChange, $"{line.Name} already plans nothing in {MonthName(fromMonth)}.");
        }

        List<CandidateStep> steps = [new(fromMonth, amount)];
        if (resumeMonth is { } resume)
        {
            decimal stored = line.PlannedAmounts.FirstOrDefault(p => p.Month == resume)?.Amount.Amount ?? 0m;
            steps.Add(new CandidateStep(resume, Money.Create(stored, PlanCalculator.Currency).Value));
        }

        Proposal candidate = Proposal.Create(_budget.Id, $"Candidate {_accepted.Count + 1}");
        foreach (CandidateStep step in steps)
        {
            candidate.Stage(ProposalChange.DatedChange(candidate.Id, lineId, step.Month, step.Amount));
        }

        return Accept(kind, line, candidate, steps, trimmedReason, fromMonth, plannedBefore, null, null, null);
    }

    private Result<CheckedCandidate, CandidateRefusal>? RefuseMonths(int fromMonth, int? resumeMonth)
    {
        foreach (int month in resumeMonth is { } resume ? new[] { fromMonth, resume } : [fromMonth])
        {
            if (month is < 1 or > PlanCalculator.MonthsInYear)
            {
                return Refuse(RefusalReason.UnknownMonth, $"{month} isn't a month of the year. Months run from 1 to 12.");
            }

            if (month < _firstOpenMonth)
            {
                return Refuse(RefusalReason.FrozenMonth, $"{MonthName(month)} is over, and months that are over never change. The first month that can change is {FirstOpenName()}.");
            }
        }

        if (resumeMonth is { } back && back <= fromMonth)
        {
            return Refuse(RefusalReason.UnknownMonth, "A pause has to resume in a month after it starts.");
        }

        return null;
    }

    private Result<CheckedCandidate, CandidateRefusal>? HardLimit(Line line, bool eventsToo)
    {
        if (line.PayslipId is not null || _budget.Payslips.Any(p => p.NetPayLineId == line.Id))
        {
            return Refuse(RefusalReason.PayslipLine, $"{line.Name} is part of a payslip, and payslip lines are never changed.");
        }

        if (line.RentalUnitId is not null)
        {
            return Refuse(RefusalReason.UtilityRecoveryLine, $"{line.Name} is utility recovery, and those lines are never changed.");
        }

        if (line.RentalShares.Count > 0)
        {
            return Refuse(RefusalReason.RentalShareLine, $"{line.Name} takes a rental share, and those lines are never changed.");
        }

        if (line.Direction == LineDirection.Income)
        {
            return Refuse(RefusalReason.IncomeLine, $"{line.Name} is income, and income is never changed.");
        }

        if (eventsToo && line.LineType == LineType.Event)
        {
            return Refuse(RefusalReason.EventLine, $"{line.Name} is an event line, which plans its own amounts in chosen months.");
        }

        return null;
    }

    private decimal PlannedIn(IReadOnlyList<Proposal> proposals, Line line, int month, PlanPreview? known = null)
    {
        PlanPreview? preview = known ?? (proposals.Count == 0 ? null : _budget.Preview(proposals, _currentMonth).Value);
        PreviewedLine? previewed = preview?.Lines.FirstOrDefault(l => l.Id == line.Id && !l.IsNew);

        return previewed?.Months.First(m => m.Month == month).Amount.Amount
            ?? line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount
            ?? 0m;
    }

    private VarianceBand Band(Line line, decimal planned)
    {
        decimal? level = _budget.RecentLevel(line, SuggestionTrigger.VariableOverTrend, _actuals.Household, _currentMonth);
        return level is { } paid ? VarianceBands.Judge(line.Direction, planned, paid) : VarianceBand.NotKnown;
    }

    private List<NetOutcome> Nets(IReadOnlyList<Proposal> proposals, PlanPreview? known = null)
    {
        PlanPreview? preview = known ?? (proposals.Count == 0 ? null : _budget.Preview(proposals, _currentMonth).Value);
        List<BudgetView> views = [.. _members.Select(m => BudgetView.Personal(_budget, m.Key, _actuals, preview))];
        List<NetOutcome> nets =
        [
            .. _members.Select((m, i) => Net(m.Key, m.Value, views[i]))
        ];
        nets.Add(Net(null, HouseholdName, BudgetView.Household(views)));

        return nets;
    }

    private NetOutcome Net(UserId? member, string name, BudgetView view)
    {
        IReadOnlyList<decimal> planned = view.Totals.NetPlanned;
        int? firstNegative = Enumerable.Range(_firstOpenMonth, Math.Max(0, PlanCalculator.MonthsInYear - _firstOpenMonth + 1))
            .Where(m => planned[m - 1] < 0)
            .Select(m => (int?)m)
            .FirstOrDefault();

        return new NetOutcome(member, name, planned, firstNegative);
    }

    private string FirstOpenName() => _firstOpenMonth > PlanCalculator.MonthsInYear ? "none this year" : MonthName(_firstOpenMonth);

    private static string MonthName(int month) =>
        month is >= 1 and <= 12 ? CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month) : month.ToString(CultureInfo.InvariantCulture);

    private static string Rand(decimal amount) => FixedAndEventJudge.FormatRand(amount);

    private static Result<T, CandidateRefusal> Refuse<T>(RefusalReason reason, string message) =>
        new CandidateRefusal(reason, message);

    private static Result<CheckedCandidate, CandidateRefusal> Refuse(RefusalReason reason, string message) =>
        Refuse<CheckedCandidate>(reason, message);
}

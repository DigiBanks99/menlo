using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// A named set of uncommitted changes to the plan: it can be kept, switched on to preview its effect, committed or
/// dismissed. A proposal is part of its budget and is only changed through it. Which proposal a member is working on is
/// session state, not part of the proposal.
/// </summary>
public sealed class Proposal : IEntity<ProposalId>, IAuditable
{
    /// <summary>The longest name a proposal can have.</summary>
    public const int MaxNameLength = 90;

    /// <summary>The longest reason a suggestion can give.</summary>
    public const int MaxReasonLength = 500;

    private readonly List<ProposalChange> _changes = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private Proposal(
        ProposalId id,
        BudgetId budgetId,
        string name)
    {
        Id = id;
        BudgetId = budgetId;
        Name = name;
    }

    /// <summary>
    /// Gets the unique identifier for this proposal.
    /// </summary>
    public ProposalId Id { get; }

    /// <summary>
    /// Gets the ID of the budget this proposal belongs to.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets the proposal's name, a label such as "Move to the new school".
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// Gets what the agent noticed that made it write this proposal, or <see langword="null"/> for a proposal a member
    /// made. A proposal with a trigger is a suggestion.
    /// </summary>
    public SuggestionTrigger? Trigger { get; private set; }

    /// <summary>
    /// Gets the line a suggestion is about, or <see langword="null"/> for a proposal a member made.
    /// </summary>
    public LineId? SuggestedLineId { get; private set; }

    /// <summary>
    /// Gets how the suggested line was doing when the agent made the suggestion, which dismissal memory compares with.
    /// </summary>
    public VarianceBand? Band { get; private set; }

    /// <summary>
    /// Gets the member whose net triggered the suggestion, or <see langword="null"/> for the household's or for no net.
    /// </summary>
    public UserId? NetMemberId { get; private set; }

    /// <summary>
    /// Gets the net's lowest planned figure when the suggestion was made, or <see langword="null"/> when no net
    /// triggered it.
    /// </summary>
    public Money? NetLowestPlanned { get; private set; }

    /// <summary>
    /// Gets the net that triggered the suggestion with its lowest planned figure, which dismissal memory keeps.
    /// </summary>
    public NetFigure? Net => NetLowestPlanned is { } lowest ? new NetFigure(NetMemberId, lowest) : null;

    /// <summary>
    /// Gets why the agent made the suggestion: what it noticed and the figures behind it.
    /// </summary>
    public string? Reason { get; private set; }

    /// <summary>
    /// Gets whether a member has worked on a suggestion, by renaming it or changing what is staged in it. The agent
    /// doesn't replace a suggestion a member has worked on.
    /// </summary>
    public bool WorkedOn { get; private set; }

    /// <summary>
    /// Gets whether the agent wrote this proposal.
    /// </summary>
    public bool IsSuggestion => Trigger is not null;

    /// <summary>
    /// Gets the changes staged into the proposal, in the order they were staged.
    /// </summary>
    public IReadOnlyList<ProposalChange> Changes => [.. _changes.OrderBy(change => change.Position)];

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
    /// Makes a proposal. Only the budget calls this, once it has checked the name.
    /// </summary>
    internal static Proposal Create(BudgetId budgetId, string name) => new(
        id: ProposalId.NewId(),
        budgetId: budgetId,
        name: name);

    /// <summary>
    /// Makes a suggestion: a proposal the agent wrote, with its reason. Only the budget calls this.
    /// </summary>
    internal static Proposal CreateSuggestion(
        BudgetId budgetId,
        string name,
        LineId lineId,
        SuggestionTrigger trigger,
        VarianceBand band,
        string reason,
        NetFigure? net = null)
    {
        Proposal proposal = Create(budgetId, name);
        proposal.Trigger = trigger;
        proposal.SuggestedLineId = lineId;
        proposal.Band = band;
        proposal.Reason = reason;
        proposal.SetNet(net);
        return proposal;
    }

    /// <summary>
    /// Whether this suggestion already says what the agent would now say. Only the budget calls this.
    /// </summary>
    internal bool Says(string name, VarianceBand band, string reason, NetFigure? net) =>
        Name == name && Band == band && Reason == reason && Net == net;

    private void SetNet(NetFigure? net)
    {
        NetMemberId = net?.MemberId;
        NetLowestPlanned = net?.LowestPlanned;
    }

    /// <summary>
    /// Replaces what the agent said, because the figures moved. The changes the agent staged go with it. Only the
    /// budget calls this.
    /// </summary>
    internal void Restate(string name, VarianceBand band, string reason, NetFigure? net)
    {
        Name = name;
        Band = band;
        Reason = reason;
        SetNet(net);
        _changes.Clear();
    }

    /// <summary>
    /// Notes that a member has worked on a suggestion. Only the budget calls this.
    /// </summary>
    internal void MarkWorkedOn()
    {
        if (IsSuggestion)
        {
            WorkedOn = true;
        }
    }

    /// <summary>
    /// Makes next year's copy of the proposal, without its changes, which the budget carries. Only the budget calls
    /// this.
    /// </summary>
    internal Proposal CopyToNextYear(BudgetId budgetId) => Create(budgetId, Name);

    /// <summary>
    /// Stages a change, which stays until it is taken out. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal void Stage(ProposalChange change)
    {
        change.Place(_changes.Count == 0 ? 1 : _changes.Max(c => c.Position) + 1);
        _changes.Add(change);
        MarkWorkedOn();
    }

    /// <summary>
    /// Stages a change the agent made into its own suggestion, which doesn't count as a member working on it. Only the
    /// budget calls this.
    /// </summary>
    internal void StageSuggested(ProposalChange change)
    {
        change.Place(_changes.Count == 0 ? 1 : _changes.Max(c => c.Position) + 1);
        _changes.Add(change);
    }

    /// <summary>
    /// Takes a change out of the proposal. Only the budget calls this.
    /// </summary>
    /// <returns>Whether the proposal had it.</returns>
    internal bool TakeOut(ProposalChangeId id)
    {
        bool tookOut = _changes.RemoveAll(c => c.Id == id) > 0;
        if (tookOut)
        {
            MarkWorkedOn();
        }

        return tookOut;
    }

    /// <summary>
    /// Takes out every change that names a line or follows it, because the line has gone, and the line's own staging when
    /// it is a new line. Only the budget calls this.
    /// </summary>
    internal void TakeOutLine(LineId lineId) => _changes.RemoveAll(c => c.Target == lineId || c.PercentageBaseLineId == lineId);

    /// <summary>
    /// Takes out the removals of changes the plan no longer has. Only the budget calls this.
    /// </summary>
    internal void TakeOutRemovals(Func<ProposalChange, bool> spent) => _changes.RemoveAll(c => c.Removes is not null && spent(c));

    /// <summary>
    /// Takes out a new trigger and every change that follows it. Only the budget calls this.
    /// </summary>
    internal void TakeOutTrigger(TriggerId triggerId)
    {
        _changes.RemoveAll(c => c.NewTriggerId == triggerId || c.TriggerId == triggerId);
        MarkWorkedOn();
    }

    /// <summary>
    /// Takes out every percentage that follows a payslip's gross pay, because the payslip has gone. Only the budget
    /// calls this.
    /// </summary>
    internal void TakeOutPayslip(PayslipId payslipId) => _changes.RemoveAll(c => c.PercentageBasePayslipId == payslipId);

    /// <summary>
    /// Puts back a change year copy dismissed, at the place it had: the changes from there on move down one. It doesn't
    /// count as a member working on the proposal. Only the budget calls this.
    /// </summary>
    internal void Restore(ProposalChange change, int position)
    {
        foreach (ProposalChange later in _changes.Where(c => c.Position >= position))
        {
            later.Place(later.Position + 1);
        }

        change.Place(position);
        _changes.Add(change);
    }

    /// <summary>
    /// Adds a copy of a change carried from last year's proposal. Only the budget calls this.
    /// </summary>
    internal void CarryChange(ProposalChange change) => Stage(change);

    /// <summary>
    /// Renames the proposal. Only the budget calls this, once it has checked the name.
    /// </summary>
    internal void Rename(string name)
    {
        Name = name;
        MarkWorkedOn();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

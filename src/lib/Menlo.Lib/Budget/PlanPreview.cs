using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// What the plan would be with some proposals switched on: worked out in memory from the stored layers and the
/// proposals' changes, for open months only, and never stored. A proposal that conflicts with one switched on before it
/// is blocked and not applied.
/// </summary>
/// <param name="Proposals">Each proposal switched on, in the order it was switched on, applied or blocked.</param>
/// <param name="Lines">The lines the applied proposals change: lines of the plan, and the new lines they propose. A line
/// they don't change isn't in it, and plans what is stored.</param>
public sealed record PlanPreview(IReadOnlyList<PreviewedProposal> Proposals, IReadOnlyList<PreviewedLine> Lines)
{
    /// <summary>
    /// Gets the triggers as the applied proposals leave them: the budget's, moved and renamed, and then the proposals'
    /// new ones.
    /// </summary>
    public IReadOnlyList<PreviewedTrigger> Triggers { get; init; } = [];
}

/// <summary>
/// A trigger as the preview has it.
/// </summary>
/// <param name="Id">The trigger's ID; for a new trigger, the ID the proposal's changes name it by.</param>
/// <param name="ProposalId">The proposal a new trigger is staged in, or <see langword="null"/> for a trigger of the
/// budget.</param>
/// <param name="Name">The trigger's name.</param>
/// <param name="ExpectedMonth">The month, from 1 to 12, it is expected in.</param>
/// <param name="State">Whether it is still expected or has happened. A new trigger is expected.</param>
/// <param name="StoredName">The name the budget has, or <see langword="null"/> for a new trigger.</param>
/// <param name="StoredMonth">The month the budget has, or <see langword="null"/> for a new trigger.</param>
public sealed record PreviewedTrigger(
    TriggerId Id,
    ProposalId? ProposalId,
    string Name,
    int ExpectedMonth,
    TriggerState State,
    string? StoredName,
    int? StoredMonth);

/// <summary>
/// A proposal switched on in a preview.
/// </summary>
/// <param name="Id">The proposal's ID.</param>
/// <param name="Name">The proposal's name.</param>
/// <param name="Conflict">What blocks it, or <see langword="null"/> when it is applied.</param>
public sealed record PreviewedProposal(ProposalId Id, string Name, ProposalConflict? Conflict)
{
    /// <summary>Gets whether the proposal is blocked, so its changes aren't in the preview.</summary>
    public bool IsBlocked => Conflict is not null;
}

/// <summary>
/// Why a proposal is blocked: it changes a line that a proposal switched on before it changes, in at least one of the
/// same months, or the same trigger, or its percentages would make a line follow itself.
/// </summary>
/// <param name="ProposalId">The proposal switched on before it that it clashes with, or <see langword="null"/> when its
/// percentages already make a loop with the plan's own.</param>
/// <param name="ProposalName">That proposal's name.</param>
/// <param name="LineId">The line both change, or the line that would follow itself, or <see langword="null"/> when they
/// change the same trigger.</param>
/// <param name="LineName">The line's name.</param>
/// <param name="Months">The open months, from 1 to 12, both change it in, earliest first; every open month for a
/// line that would follow itself, and none for a trigger.</param>
/// <param name="IsLoop">Whether it is blocked because the line would follow itself.</param>
public sealed record ProposalConflict(
    ProposalId? ProposalId,
    string? ProposalName,
    LineId? LineId,
    string? LineName,
    IReadOnlyList<int> Months,
    bool IsLoop = false)
{
    /// <summary>Gets the trigger both change, or <see langword="null"/> when they clash over a line.</summary>
    public TriggerId? TriggerId { get; init; }

    /// <summary>Gets the name the budget has for that trigger.</summary>
    public string? TriggerName { get; init; }
}

/// <summary>
/// A line as the preview plans it.
/// </summary>
/// <param name="Id">The line's ID; for a new line, the ID the proposal's changes name it by.</param>
/// <param name="ProposalId">The proposal a new line is staged in, or <see langword="null"/> for a line of the plan.</param>
/// <param name="CategoryId">The category the line sits in.</param>
/// <param name="Name">The line's name.</param>
/// <param name="Direction">Whether the line is income or an expense.</param>
/// <param name="LineType">The line's type.</param>
/// <param name="Months">Each of the twelve months, January first.</param>
public sealed record PreviewedLine(
    LineId Id,
    ProposalId? ProposalId,
    CategoryId CategoryId,
    string Name,
    LineDirection Direction,
    LineType LineType,
    IReadOnlyList<PreviewedMonth> Months)
{
    /// <summary>Gets whether the line is a new line a proposal stages, which isn't in the plan.</summary>
    public bool IsNew => ProposalId is not null;

    /// <summary>
    /// Gets the percentage of its base the line plans each month in the preview, the plan's own or a proposal's, or
    /// <see langword="null"/> when it plans its own amounts.
    /// </summary>
    public Percentage? Percentage { get; init; }

    /// <summary>Gets the yearly changes the line has in the preview; one a proposal stages has the staged change's ID.</summary>
    public IReadOnlyCollection<YearlyChange> YearlyChanges { get; init; } = [];

    /// <summary>Gets the seasonal variations the line has in the preview; one a proposal stages has the staged change's
    /// ID.</summary>
    public IReadOnlyCollection<SeasonalVariation> SeasonalVariations { get; init; } = [];

    /// <summary>Gets the conditional changes the line has in the preview; one a proposal stages has the staged change's
    /// ID.</summary>
    public IReadOnlyCollection<ConditionalChange> ConditionalChanges { get; init; } = [];

    /// <summary>Gets the triggered who-pays changes the line has in the preview; one a proposal stages has the staged
    /// change's ID.</summary>
    public IReadOnlyCollection<TriggeredPayerChange> TriggeredPayerChanges { get; init; } = [];

    /// <summary>Gets the triggered rental shares the line has in the preview; one a proposal stages has the staged change's
    /// ID.</summary>
    public IReadOnlyCollection<TriggeredRentalShare> TriggeredRentalShares { get; init; } = [];

    /// <summary>
    /// Gets who pays for each of the twelve months, January first, when an applied proposal changes the line or moves a
    /// trigger it follows, or when the line is new, in which case it is who it was staged with; otherwise it is empty and the stored
    /// payers pay.
    /// </summary>
    public IReadOnlyList<ProposedPayers> Payers { get; init; } = [];

    /// <summary>
    /// Gets how much of the line each rental unit carries in each of the twelve months, January first, when an applied
    /// proposal changes the line's rental shares or moves a trigger they follow; otherwise it is empty and the stored shares stand.
    /// </summary>
    public IReadOnlyList<ProposedRentalShares> RentalShares { get; init; } = [];
}

/// <summary>
/// Who pays for a line in one month of a preview.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Payers">The members who pay, with the share each pays.</param>
/// <param name="IsProposed">Whether an applied proposal changes who pays in this month.</param>
public sealed record ProposedPayers(int Month, IReadOnlyList<Payer> Payers, bool IsProposed);

/// <summary>
/// How much of a line its rental units carry in one month of a preview.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Shares">The rental units that carry some of it, each with its percentage.</param>
public sealed record ProposedRentalShares(int Month, IReadOnlyList<RentalUnitShare> Shares);

/// <summary>
/// The percentage of a line a rental unit carries in a month.
/// </summary>
/// <param name="RentalUnitId">The rental unit.</param>
/// <param name="Percent">The percentage, above 0 and at most 100.</param>
public sealed record RentalUnitShare(RentalUnitId RentalUnitId, decimal Percent);

/// <summary>
/// One month of a line in a preview. A frozen month keeps what is stored.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Amount">What the month plans with the proposals applied.</param>
/// <param name="StoredAmount">What the month plans now, R0 for a new line.</param>
/// <param name="CalculatedAmount">What the layers beneath an override work out, when the month is overridden;
/// otherwise <see langword="null"/>.</param>
/// <param name="Layers">The layers that shape the month, lowest first, with the proposals' changes among them.</param>
/// <param name="IsProposed">Whether an applied proposal changes the line in this month.</param>
public sealed record PreviewedMonth(
    int Month,
    Money Amount,
    Money StoredAmount,
    Money? CalculatedAmount,
    IReadOnlyList<PlanLayer> Layers,
    bool IsProposed);

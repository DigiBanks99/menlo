using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.ValueObjects;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace Menlo.Api.Mcp;

/// <summary>
/// The tools for a budget's proposals, as the member who signed in: list and preview them, make and rename them, and put
/// changes into them, edit those and take them out. None of them commits or dismisses a proposal: a member does that in
/// the app. The ones that write follow the list convention of <see cref="ToolList"/>.
/// </summary>
[McpServerToolType]
public sealed class BudgetProposalTools
{
    private const string MemberDecides =
        "A member commits or dismisses a proposal in the Menlo app; there is no tool for it. Don't make the same changes in the budget itself instead, unless the member asks for that. ";

    private const string Convention =
        "Call list_proposals first and pass its version; every answer carries the budget's new version, so the next call can use it without reading again. " +
        "The items are checked one by one: accepted items are saved together, and a refused item changes nothing and comes back with its position (counting from 0), what it names and a reason, so fix those and send them again. " +
        "If version is missing or the budget has changed since, the whole call is refused and nothing is saved. " +
        "The budget's own amounts stay as they are. ";

    private const string VersionHelp = "Required: the budget's version from list_proposals or get_budget, or from the last answer. If it is missing, or the budget has changed since, the call is refused and nothing is saved.";

    private const string YearHelp = "The calendar year, e.g. 2027.";

    [McpServerTool(Name = "list_proposals", ReadOnly = true)]
    [Description("Lists a year's proposals, by name. A proposal is a set of changes the household is considering: it changes nothing in the budget until a member commits it. " + MemberDecides + "Each has an id, a name and its changes in order: a change's id, its kind (as add_proposal_changes takes it) and what it holds: lineId, month or months, amount (rands), percent, triggerId, line (a newLine's), payers, rentalUnitId, percentage, name and removes. A proposal Menlo's own agent wrote also has suggestion: what it noticed (trigger), the lineId it is about, the reason with the figures, and workedOn, whether a member has worked on it. The answer also has the budget's version, for the tools that change proposals. Fails if the year has no budget.")]
    public static async Task<ProposalsAnswer> ListProposals(
        BudgetProposalHandlers proposals,
        BudgetPlanHandlers budget,
        [Description(YearHelp)] int year,
        CancellationToken cancellationToken) =>
        new(
            await budget.GetVersionAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year),
            await proposals.ListAsync(year, cancellationToken) ?? []);

    [McpServerTool(Name = "preview_proposals", ReadOnly = true)]
    [Description("Works out what a year's budget would be with one or more proposals applied, as the budget page shows it; nothing is saved, and what a member has switched on in the app is neither read nor changed. Give the proposals in the order to apply them: one that clashes with a proposal before it is blocked and left out. The answer has proposals (each with its id, name, whether it is applied, and for a blocked one its conflict: the other proposal, the line or trigger and the months), lines (every line the proposals change: lineId, name, the twelve months as they would be, January first, and storedMonths as the budget has them; a line the proposal adds has its proposalId and no storedMonths), and the monthly totals of the household, every member and every rental unit twice: previewed, with the proposals, and stored, as the budget is, both in the shape of get_totals. A change of who pays or of a rental share leaves a line's months as they are, so look for it in the totals. An unknown proposal is refused with the reason. Fails if the year has no budget.")]
    public static async Task<ProposalPreviewAnswer> PreviewProposals(
        BudgetPlanHandlers budget,
        BudgetTotals totals,
        [Description(YearHelp)] int year,
        [Description("The ids of the proposals to apply, in order, from list_proposals or add_proposals.")] IReadOnlyList<Guid> proposalIds,
        CancellationToken cancellationToken)
    {
        if (proposalIds is null or { Count: 0 })
        {
            throw new McpException("proposalIds must name at least one proposal. Use ids from list_proposals.");
        }

        PlanDto previewed = BudgetTotals.Read(await budget.GetAsync(year, proposalIds, cancellationToken), year);

        return new ProposalPreviewAnswer(
            year,
            [.. (previewed.Proposals ?? []).Select(p => new PreviewedProposalItem(p.Id, p.Name, !p.Blocked, p.Conflict))],
            [
                .. previewed.Categories
                    .SelectMany(category => category.Lines)
                    .Where(line => line.StoredMonths is not null || line.ProposalId is not null)
                    .Select(line => new PreviewedLineItem(line.Id, line.Name, line.Direction, line.Months, line.StoredMonths, line.ProposalId))
            ],
            await totals.ReadAllAsync(year, cancellationToken, proposalIds),
            await totals.ReadAllAsync(year, cancellationToken));
    }

    [McpServerTool(Name = "add_proposals", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Makes empty proposals in a year, each with a name of at most 90 characters, such as 'Holiday in March'. Use one to try changes out before the household decides. " + MemberDecides + "Two proposals can have the same name, so check list_proposals before you make one again. Each accepted item answers the proposal's id: put changes into it with add_proposal_changes.")]
    public static async Task<ListAnswer> AddProposals(
        ToolList list,
        BudgetProposalHandlers proposals,
        [Description(YearHelp)] int year,
        [Description("The proposals to make: { name }.")] IReadOnlyList<ProposalNameItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<ProposalDto, BudgetError> created = await proposals.CreateAsync(year, new CreateProposalRequest(item.Name), cancellationToken, save: false);
            return created.IsSuccess
                ? ItemAnswer.Ok(position, created.Value.Id, created.Value.Name, created: true)
                : ItemAnswer.Refused(position, null, item.Name, created.Error);
        }, cancellationToken);

    [McpServerTool(Name = "rename_proposals", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Renames proposals, by the ids list_proposals gives. A name has at most 90 characters. A proposal's changes stay as they are.")]
    public static async Task<ListAnswer> RenameProposals(
        ToolList list,
        BudgetProposalHandlers proposals,
        [Description(YearHelp)] int year,
        [Description("The renames: { proposalId, name }.")] IReadOnlyList<RenameProposalItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<ProposalDto, BudgetError> renamed = await proposals.RenameAsync(
                year, item.ProposalId, new RenameProposalRequest(item.Name), cancellationToken, save: false);
            return renamed.IsSuccess
                ? ItemAnswer.Ok(position, item.ProposalId, renamed.Value.Name)
                : Refused(position, item.ProposalId, item.Name, renamed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "add_proposal_changes", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + MemberDecides + "Puts changes into proposals. Every item has a proposalId and a kind, and what its kind needs: "
        + "datedChange (a line's monthly amount from a month onwards: lineId, month, amount); "
        + "eventAmount (an event line's amount in one month: lineId, month, amount); "
        + "override (one month's amount on any line: lineId, month, amount); "
        + "yearlyChange (a rise or fall every year from a month: lineId, month, and percent or amount); "
        + "seasonalVariation (a rise or fall in the same months every year: lineId, months, and percent or amount); "
        + "conditionalChange (a rise or fall from a trigger's month: lineId, triggerId, and percent or amount); "
        + "payersChange (who pays from a month: lineId, month, payers); "
        + "rentalShareChange (a rental unit's share of an expense line from a month: lineId, month, rentalUnitId, percent, where 0 ends it); "
        + "percentageChange (a line's amount as a percentage of a base: lineId, percentage, where null clears it); "
        + "newLine (line); "
        + "newTrigger (something expected to happen: name, month); "
        + "triggerChange (another month or name for a trigger: triggerId, and month, name or both); "
        + "removal (takes a change the budget has off a line: lineId, removes); "
        + "triggeredPayers (who pays from a trigger's month: lineId, triggerId, payers); "
        + "triggeredRentalShare (a rental unit's share from a trigger's month: lineId, triggerId, rentalUnitId, percent). "
        + "Each accepted item answers the change's id. A newLine's id is also its lineId, and a newTrigger's id its triggerId, for later changes in the same proposal: add the line or trigger first and use its id in a later call. "
        + "A datedChange, eventAmount, override or payersChange for a line and month the proposal already has, a rentalShareChange for the same unit too, and a line's percentageChange or a trigger's triggerChange replace the values of the one there and keep its id; the other kinds are added beside it.")]
    public static async Task<ListAnswer> AddProposalChanges(
        ToolList list,
        BudgetProposalHandlers proposals,
        [Description(YearHelp)] int year,
        [Description("The changes: { proposalId, kind, ... } with what the kind needs.")] IReadOnlyList<AddProposalChangeItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposals.StageAsync(
                year,
                item.ProposalId,
                new StageProposalChangeRequest(
                    item.Kind,
                    item.LineId,
                    item.Month,
                    ReadAmount(item.Amount),
                    item.Percent,
                    item.TriggerId,
                    item.Line is { } line
                        ? new AddLineRequest(line.CategoryId, line.Name, line.Direction, line.LineType, line.Payers, line.Beneficiary, line.CanBeCut)
                        : null,
                    item.Payers,
                    item.Months,
                    item.RentalUnitId,
                    item.Percentage,
                    item.Name,
                    item.Removes),
                cancellationToken,
                save: false);
            return staged.IsSuccess
                ? ItemAnswer.Ok(position, staged.Value.Id, NameOf(staged.Value))
                : Refused(position, item.ProposalId, item.Line?.Name ?? item.Name, staged.Error);
        }, cancellationToken);

    [McpServerTool(Name = "change_proposal_changes", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Gives changes in proposals other values, by the ids list_proposals gives. Every item has the proposalId, the changeId and only the values to change, in the fields the change was added with; what is left out stays. A change keeps its kind, its line and its place. Where a change rises by percent or amount, giving one takes the place of the other. A newLine's name, lineType, payers and beneficiary are given in line. A removal has no values: take it out with remove_proposal_changes. An item that would make a change the same as another in the proposal, such as one for the same line and month, is refused. Each accepted item answers the change's id.")]
    public static async Task<ListAnswer> ChangeProposalChanges(
        ToolList list,
        BudgetProposalHandlers proposals,
        [Description(YearHelp)] int year,
        [Description("The edits: { proposalId, changeId, ... } with the values to change.")] IReadOnlyList<ChangeProposalChangeItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<ProposalChangeDto, BudgetError> edited = await proposals.EditChangeAsync(
                year,
                item.ProposalId,
                item.ChangeId,
                new EditProposalChangeRequest(
                    item.Month,
                    ReadAmount(item.Amount),
                    item.Percent,
                    item.TriggerId,
                    item.Line,
                    item.Payers,
                    item.Months,
                    item.RentalUnitId,
                    item.Percentage,
                    item.Name),
                cancellationToken,
                save: false);
            return edited.IsSuccess
                ? ItemAnswer.Ok(position, item.ChangeId, NameOf(edited.Value))
                : Refused(position, item.ChangeId, item.Line?.Name ?? item.Name, edited.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_proposal_changes", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Takes changes out of proposals, by the ids list_proposals gives; the rest of the proposal stays. Taking out a newLine or newTrigger also takes out the changes in the proposal that name it, and the answer lists those in alsoRemoved. Each accepted item answers the change's id. An empty proposal stays until a member dismisses it in the Menlo app.")]
    public static async Task<ListAnswer> RemoveProposalChanges(
        ToolList list,
        BudgetProposalHandlers proposals,
        [Description(YearHelp)] int year,
        [Description("The changes to take out: { proposalId, changeId }.")] IReadOnlyList<ProposalChangeItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<IReadOnlyList<ProposalChangeDto>, BudgetError> takenOut = await proposals.TakeOutAsync(
                year, item.ProposalId, item.ChangeId, cancellationToken, save: false);
            return takenOut.IsSuccess
                ? ItemAnswer.Ok(position, item.ChangeId) with { AlsoRemoved = takenOut.Value is { Count: > 0 } others ? others : null }
                : Refused(position, item.ChangeId, null, takenOut.Error);
        }, cancellationToken);

    private static string? NameOf(ProposalChangeDto change) => change.Line?.Name ?? change.Name;

    private static decimal? ReadAmount(string? text)
    {
        if (text is null)
        {
            return null;
        }

        decimal amount = AmountParser.ParseSigned(text);

        return Money.IsStorable(amount) ? amount : throw new McpException($"'{text}' is too large an amount.");
    }

    // The domain's reasons, with the correction to make in the proposal rather than in the budget
    private static ItemAnswer Refused(int position, Guid id, string? name, BudgetError error)
    {
        ItemAnswer refused = ItemAnswer.Refused(position, id, name, error);

        return error switch
        {
            LineNotFoundError => refused with { Reason = "No such line in this year's budget or this proposal. Use a line's id from get_budget, or the id of a newLine in the same proposal." },
            TriggerNotFoundError => refused with { Reason = "No such trigger in this year's budget or this proposal. Use a trigger's id from list_triggers, or the id of a newTrigger in the same proposal." },
            LineIsCalculatedError => refused with { Reason = $"{error.Message} Change its percentage with a percentageChange in the proposal, or clear it there (percentage: null) first." },
            _ => refused
        };
    }
}

/// <summary>What <c>list_proposals</c> answers.</summary>
/// <param name="Version">The budget's version, for the tools that change proposals.</param>
/// <param name="Proposals">The year's proposals, by name.</param>
public sealed record ProposalsAnswer(string Version, IReadOnlyList<ProposalDto> Proposals);

/// <summary>What <c>preview_proposals</c> answers.</summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Proposals">The proposals, in the order given, each applied or blocked.</param>
/// <param name="Lines">Every line the applied proposals change or add.</param>
/// <param name="Previewed">The totals with the applied proposals.</param>
/// <param name="Stored">The totals as the budget is.</param>
public sealed record ProposalPreviewAnswer(
    int Year,
    IReadOnlyList<PreviewedProposalItem> Proposals,
    IReadOnlyList<PreviewedLineItem> Lines,
    TotalsAnswer Previewed,
    TotalsAnswer Stored);

/// <summary>A previewed proposal: applied, or blocked by a conflict with one before it.</summary>
public sealed record PreviewedProposalItem(Guid Id, string Name, bool Applied, ProposalConflictDto? Conflict);

/// <summary>A line a preview changes: its twelve months with the proposals, and as the budget has them.</summary>
public sealed record PreviewedLineItem(
    Guid LineId,
    string Name,
    LineDirection Direction,
    IReadOnlyList<decimal> Months,
    IReadOnlyList<decimal>? StoredMonths,
    Guid? ProposalId);

/// <summary>One proposal of an <c>add_proposals</c> list: <c>{ name }</c>.</summary>
public sealed record ProposalNameItem([property: Description("The proposal's name, at most 90 characters.")] string? Name);

/// <summary>One rename of a <c>rename_proposals</c> list: <c>{ proposalId, name }</c>.</summary>
public sealed record RenameProposalItem(
    [property: Description("The proposal to rename, from list_proposals.")] Guid ProposalId,
    [property: Description("The proposal's new name, at most 90 characters.")] string? Name);

/// <summary>One change of a <c>remove_proposal_changes</c> list: <c>{ proposalId, changeId }</c>.</summary>
public sealed record ProposalChangeItem(
    [property: Description("The proposal, from list_proposals.")] Guid ProposalId,
    [property: Description("The change to take out: the id of one of the proposal's changes.")] Guid ChangeId);

/// <summary>One change of an <c>add_proposal_changes</c> list: <c>{ proposalId, kind, ... }</c>.</summary>
public sealed record AddProposalChangeItem(
    [property: Description("The proposal, from list_proposals or add_proposals.")] Guid ProposalId,
    [property: Description("What kind of change it is, which says what else it needs.")] ProposalChangeKind? Kind,
    [property: Description("The line, from get_budget, or the id of a newLine in the same proposal.")] Guid? LineId = null,
    [property: Description("The month, 1 to 12, the change is in or starts in, or a trigger is expected in. A datedChange, payersChange or rentalShareChange that starts before the current month takes effect from the current month; the other kinds can't be before it.")] int? Month = null,
    [property: Description("The months, each 1 to 12, of a seasonalVariation.")] IReadOnlyList<int>? Months = null,
    [property: Description("An amount in rands as a decimal string, such as \"2200.00\": a line's amount, not below zero, or a rise, negative for a fall. A rise has this or percent.")] string? Amount = null,
    [property: Description("A rise as a percentage such as 10 for +10%, not below -100, or a rental unit's share, 0 to 100.")] decimal? Percent = null,
    [property: Description("The trigger, from list_triggers, or the id of a newTrigger in the same proposal.")] Guid? TriggerId = null,
    [property: Description("The line a newLine adds.")] ProposedLineItem? Line = null,
    [property: Description("Who pays, with whole-number percents adding to 100.")] IReadOnlyList<PayerDto>? Payers = null,
    [property: Description("The rental unit, from list_rental_units.")] Guid? RentalUnitId = null,
    [property: Description("What the line is worth as a percentage of its base: { rate, baseLineId } to follow a line (a newLine's id too), or { rate, basePayslipId } to follow a payslip's gross; null clears it.")] PercentageValue? Percentage = null,
    [property: Description("The name of a newTrigger, or the new name of a triggerChange.")] string? Name = null,
    [property: Description("What a removal takes off the line: { kind, month } for an override or eventAmount, or { kind, id } for a yearlyChange, seasonalVariation, conditionalChange, triggeredPayers or triggeredRentalShare, with its id from get_budget.")] RemovedChangeDto? Removes = null);

/// <summary>The line a <c>newLine</c> adds.</summary>
public sealed record ProposedLineItem(
    [property: Description("The id of the lowest-level category, from list_categories.")] Guid CategoryId,
    [property: Description("The line's name.")] string? Name,
    [property: Description("'income' or 'expense'.")] LineDirection? Direction,
    [property: Description("'fixed', 'variable', 'provision' or 'event'. An 'event' line gets its amounts from eventAmount changes, the others from a datedChange.")] LineType? LineType,
    [property: Description("Who pays, with whole-number percents adding to 100.")] IReadOnlyList<PayerDto>? Payers,
    [property: Description("Who the line is for: { memberId } or { tagId } or { household: true }.")] BeneficiaryDto? Beneficiary,
    [property: Description("Whether the line may be suggested for cutting.")] bool CanBeCut = false);

/// <summary>One edit of a <c>change_proposal_changes</c> list: <c>{ proposalId, changeId, ... }</c>.</summary>
public sealed record ChangeProposalChangeItem(
    [property: Description("The proposal, from list_proposals.")] Guid ProposalId,
    [property: Description("The change to edit: the id of one of the proposal's changes.")] Guid ChangeId,
    [property: Description("The month, 1 to 12.")] int? Month = null,
    [property: Description("The months, each 1 to 12, of a seasonalVariation.")] IReadOnlyList<int>? Months = null,
    [property: Description("The amount in rands as a decimal string, such as \"2200.00\". Takes the place of percent where a change has one or the other.")] string? Amount = null,
    [property: Description("The percentage. Takes the place of amount where a change has one or the other.")] decimal? Percent = null,
    [property: Description("Another trigger to follow, from list_triggers, or the id of a newTrigger in the same proposal.")] Guid? TriggerId = null,
    [property: Description("A newLine's new values: { name?, lineType?, payers?, beneficiary? }.")] EditProposedLineRequest? Line = null,
    [property: Description("Who pays, with whole-number percents adding to 100.")] IReadOnlyList<PayerDto>? Payers = null,
    [property: Description("The rental unit, from list_rental_units.")] Guid? RentalUnitId = null,
    [property: Description("A percentageChange's { rate, baseLineId } or { rate, basePayslipId }; null clears the line's percentage. Leave out to keep it.")] PercentageValue? Percentage = null,
    [property: Description("The name of a newTrigger or triggerChange.")] string? Name = null);

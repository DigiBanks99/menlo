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

/// <summary>The budget tools Claude can call, as the member who signed in.</summary>
[McpServerToolType]
public sealed class BudgetTools
{
    [McpServerTool(Name = "list_categories", ReadOnly = true)]
    [Description("Lists a year's budget categories as a tree (two levels): each has an id, name, parentId (null at the root) and children. Call it before adding or changing categories or lines to get IDs. Fails if the year has no budget: the budget must be created in Menlo first.")]
    public static async Task<IReadOnlyList<CategoryDto>> ListCategories(
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        await import.ListCategoriesAsync(year, cancellationToken);

    [McpServerTool(Name = "list_members", ReadOnly = true)]
    [Description("Lists the household members who have signed in to Menlo: userId and displayName. Only these can be payers or member beneficiaries of a line. Call it before add_lines.")]
    public static async Task<IReadOnlyList<MemberItem>> ListMembers(MemberHandlers members, CancellationToken cancellationToken) =>
        [.. (await members.ListAsync(cancellationToken)).Select(m => new MemberItem(m.Id, m.DisplayName))];

    [McpServerTool(Name = "list_beneficiary_tags", ReadOnly = true)]
    [Description("Lists the beneficiary tags (id and name): named stand-ins for people who don't sign in to Menlo, such as a child. Call it before add_lines to get tag IDs.")]
    public static async Task<IReadOnlyList<BeneficiaryTagDto>> ListBeneficiaryTags(BeneficiaryTagHandlers tags, CancellationToken cancellationToken) =>
        await tags.ListAsync(cancellationToken);

    [McpServerTool(Name = "list_rental_units", ReadOnly = true)]
    [Description("Lists the rental units (id and name): the parts of the property the household lets to a tenant. They belong to the household, not to a year. Call it before add_lines with a rentalUnitId, set_rental_shares or rename_rental_units.")]
    public static async Task<IReadOnlyList<RentalUnitDto>> ListRentalUnits(RentalUnitHandlers rentalUnits, CancellationToken cancellationToken) =>
        await rentalUnits.ListAsync(cancellationToken);

    [McpServerTool(Name = "list_payslips", ReadOnly = true)]
    [Description("Lists a year's payslips: each has an id, name, owner (ownerId, a userId from list_members), its net pay line (netPay: the income line whose amounts Menlo works out from the payslip's lines, with its amount for each month) and its lines (lines: id, name, direction and the kind each has on the payslip: earning, companyContribution, deductionBeforeTax, tax or deductionAfterTax; the net pay line is not among them). Call it before renaming or removing payslips or joining lines to one with change_lines. Fails if the year has no budget: the budget must be created in Menlo first.")]
    public static async Task<IReadOnlyList<PayslipItem>> ListPayslips(
        PayslipHandlers payslips,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        [.. (await payslips.ListAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year)).Select(p => new PayslipItem(
            p.Payslip.Id,
            p.Payslip.Name,
            p.Payslip.OwnerId,
            new PayslipNetPayItem(p.Payslip.NetPay.Id, p.Payslip.NetPay.Name, [.. p.Payslip.NetPayPlan.Select(m => new PlannedMonthItem(m.Month, m.Amount))]),
            [.. p.Lines.Select(l => new PayslipLineItem(l.Id, l.Name, l.Direction, l.PayslipKind))]))];

    [McpServerTool(Name = "add_triggered_changes", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description("Call get_budget first to read the budget, and pass its version: if the budget has changed since (or version is missing), the call is refused with \"The budget changed since you read it. Call get_budget again.\" and nothing is saved. Use it for a change that begins when something happens, such as +10% from the month a new job starts or -R500 once a loan is paid off: the line rises or falls by the rate from the month of the trigger onwards, and moves when the trigger moves. One call names one trigger, { name, expectedMonth }, so several triggers are several calls. The trigger is found by name (trimmed, ignoring case): it is used if it is expected in that month, created if the budget has none, and the call is refused, naming the existing trigger and its month, if the budget already has one of that name in another month. expectedMonth is 1 to 12 and can't be before the current month. Each item is { lineId, percent | amount }: give exactly one of percent (a number such as 10 for +10%, not below -100) or amount (a decimal string in rands with at most two decimal places, negative for a fall, such as \"500.00\" or \"-500.00\"). Do not use it for an 'event' line: it has no effect there and is refused. Use add_seasonal_variations instead for a change in only some months that doesn't depend on something happening, and commit_amounts for an amount that changes from a month onwards. An item that has the same trigger and the same rate as a change already on the line is skipped with created=false, so a repeated call adds nothing; a different rate on the same trigger is added and stacks. A refusal lists every refused item (the line and the reason) in one answer and saves nothing, even for the items that were fine, and a trigger the call would have created is not created. Answers the trigger (triggerId, triggerCreated) and each item, in order, with the change's id, lineId, created, and each month the line now has from the current month (months).")]
    public static async Task<TriggeredChangesAnswer> AddTriggeredChanges(
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The trigger every change follows: { name, expectedMonth } with expectedMonth 1 to 12.")] TriggerReference trigger,
        [Description("The changes to add: { lineId, percent | amount }.")] IReadOnlyList<TriggeredChange> items,
        [Description("Required: the budget's version from get_budget. If it is missing, or the budget has changed since, the call is refused and nothing is saved.")] string? version = null,
        CancellationToken cancellationToken = default)
    {
        if (trigger is null)
        {
            throw new McpException("trigger must be { name, expectedMonth }.");
        }

        if (items is null || items.Count == 0 || items.Any(i => i is null))
        {
            throw new McpException("items must list { lineId, percent | amount } for each change, at least one.");
        }

        // An amount that can't be read is refused with the rest of the batch, not alone: its item is sent with no rate
        // so the domain refuses it too and nothing is saved
        Dictionary<int, string> unreadable = [];
        List<TriggeredChangeBatchItem> batch = [];
        for (int index = 0; index < items.Count; index++)
        {
            TriggeredChange item = items[index];
            decimal? amount = null;
            decimal? percent = item.Percent;
            if (item.Amount is not null)
            {
                try
                {
                    amount = AmountParser.ParseSigned(item.Amount);
                    if (!Money.IsStorable(amount.Value))
                    {
                        unreadable[index] = $"'{item.Amount}' is too large an amount.";
                    }
                }
                catch (McpException exception)
                {
                    unreadable[index] = exception.Message;
                }

                if (unreadable.ContainsKey(index))
                {
                    amount = null;
                    percent = null;
                }
            }

            batch.Add(new TriggeredChangeBatchItem(item.LineId, percent, amount));
        }

        Result<TriggeredChangesResult, BudgetError> added = await plan.AddTriggeredChangesAsync(
            year,
            new TriggeredChangeTrigger(trigger.Name, trigger.ExpectedMonth),
            batch,
            version ?? string.Empty,
            cancellationToken);
        if (added.IsFailure)
        {
            throw added.Error switch
            {
                BudgetNotFoundError => BudgetImport.NoBudget(year),
                BudgetChangedError => BudgetImport.StaleVersionRefused(),
                TriggerNameInOtherMonthError clash => BudgetImport.RefusedBatch(
                    [new RefusedItem(null, clash.ExistingMonth, $"The budget already has a trigger named '{clash.Name}' expected in month {clash.ExistingMonth}, not month {trigger.ExpectedMonth}. Use month {clash.ExistingMonth}, or a different name for a different trigger.")]),
                TriggerMonthFrozenError frozen => BudgetImport.RefusedBatch(
                    [new RefusedItem(null, frozen.Month, $"{frozen.Message} Month {frozen.Month} is before the current month.")]),
                InvalidMonthError invalid => BudgetImport.RefusedBatch(
                    [new RefusedItem(null, invalid.Month, $"Month {invalid.Month} is not valid; use 1 to 12.")]),
                InvalidTriggerNameError => BudgetImport.RefusedBatch([new RefusedItem(null, null, added.Error.Message)]),
                TriggeredChangesRefusedError batchRefused => BudgetImport.RefusedBatch(
                    [.. TriggeredReasonsFor(items, unreadable, batchRefused.Refusals)]),
                _ => BudgetImport.Refused(added.Error),
            };
        }

        return new TriggeredChangesAnswer(
            added.Value.Trigger.Id,
            added.Value.TriggerCreated,
            [.. added.Value.Items.Select(r => new TriggeredChangeItem(
                r.Change.Id,
                r.Change.LineId,
                r.Created,
                [.. r.Change.Months.Select(m => new PlannedMonthItem(m.Month, m.Amount))]))]);
    }

    // The refusals of the batch in the order of its items: an amount that couldn't be read, or what the domain refused
    private static IEnumerable<RefusedItem> TriggeredReasonsFor(
        IReadOnlyList<TriggeredChange> items,
        Dictionary<int, string> unreadable,
        IReadOnlyList<TriggeredChangeRefusal> domain)
    {
        for (int index = 0; index < items.Count; index++)
        {
            if (unreadable.TryGetValue(index, out string? reason))
            {
                yield return new RefusedItem(items[index].LineId, null, reason);
            }
            else if (domain.FirstOrDefault(d => d.Index == index) is { } refusal)
            {
                yield return new RefusedItem(refusal.LineId, null, TriggeredReasonFor(refusal.Error));
            }
        }
    }

    private static string TriggeredReasonFor(BudgetError error) => error switch
    {
        LineNotFoundError => "No such line in this year's budget. Use ids from get_budget or add_lines for this year.",
        TriggeredChangeOnEventLineError => $"{error.Message} Use a line that isn't an event line.",
        _ => error.Message,
    };

    [McpServerTool(Name = "remove_budget_adjustments", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description("Call get_budget first to read the budget, and pass its version: if the budget has changed since (or version is missing), the call is refused with \"The budget changed since you read it. Call get_budget again.\" and nothing is saved. Removes seasonal variations and triggered changes: ids is a list of the ids of a line's seasonalVariations and conditionalChanges exactly as get_budget lists them. Use it only for ids you read from get_budget; never guess or reuse an id from another year. A correction is a removal followed by an add: remove the wrong one here, then call add_seasonal_variations or add_triggered_changes with the right rate. Each line recalculates from the current month; months before it keep the amounts they had. It never removes a trigger, even one no line follows any more: triggers are removed in Menlo. An id that is not a seasonal variation or a triggered change of this year's budget (unknown, or from another budget) is refused, naming the id; a refusal lists every bad id in one answer and saves nothing, even for the ids that were fine. A repeated id is removed once. Answers each id, in order, with its lineId, its kind (seasonalVariation or triggeredChange) and each month the line now has from the current month (months).")]
    public static async Task<IReadOnlyList<AdjustmentRemovalItem>> RemoveBudgetAdjustments(
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids to remove: the ids of seasonalVariations and conditionalChanges from get_budget.")] IReadOnlyList<Guid> ids,
        [Description("Required: the budget's version from get_budget. If it is missing, or the budget has changed since, the call is refused and nothing is saved.")] string? version = null,
        CancellationToken cancellationToken = default)
    {
        if (ids is null || ids.Count == 0)
        {
            throw new McpException("ids must list the id of each seasonal variation or triggered change to remove, at least one.");
        }

        Result<IReadOnlyList<AdjustmentRemovalResult>, BudgetError> removed = await plan.RemoveAdjustmentsAsync(
            year,
            ids,
            version ?? string.Empty,
            cancellationToken);
        if (removed.IsFailure)
        {
            throw removed.Error switch
            {
                BudgetNotFoundError => BudgetImport.NoBudget(year),
                BudgetChangedError => BudgetImport.StaleVersionRefused(),
                AdjustmentRemovalRefusedError batchRefused => BudgetImport.RefusedBatch(
                    [.. batchRefused.Refusals.Select(r => new RefusedItem(null, null, $"id {r.Id}: not a seasonal variation or triggered change of this year's budget. Use ids from get_budget for this year."))]),
                _ => BudgetImport.Refused(removed.Error),
            };
        }

        return [.. removed.Value.Select(r => new AdjustmentRemovalItem(
            r.Id,
            r.LineId,
            r.Kind,
            [.. r.Months.Select(m => new PlannedMonthItem(m.Month, m.Amount))]))];
    }

    [McpServerTool(Name = "get_budget", ReadOnly = true)]
    [Description("Reads a year's whole budget: every category (with isSetUp, whether the member has saved its form) and its lines, each with its amount for the twelve months (months, January first), its total, its seasonal variations and its triggered changes (with ids, rates, months and the trigger's id), then the budget's triggers (id, name, expectedMonth, state; earliest month first) and its version, an opaque string that changes whenever the budget is changed. Call it before changing the budget, and after an import to compare totals with the workbook. Fails if the year has no budget.")]
    public static async Task<BudgetReadDto> GetBudget(
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        await plan.GetBudgetAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);
}

/// <summary>The trigger a triggered change batch follows: <c>{ name, expectedMonth }</c>.</summary>
public sealed record TriggerReference(string? Name, int ExpectedMonth);

/// <summary>One change of a triggered change batch: <c>{ lineId, percent | amount }</c>.</summary>
public sealed record TriggeredChange(Guid LineId, decimal? Percent, string? Amount);

/// <summary>A triggered change a call answered with, and what its line now plans from the current month.</summary>
public sealed record TriggeredChangeItem(Guid Id, Guid LineId, bool Created, IReadOnlyList<PlannedMonthItem> Months);

/// <summary>What <c>add_triggered_changes</c> answered: the trigger, whether the call created it, and each item.</summary>
public sealed record TriggeredChangesAnswer(Guid TriggerId, bool TriggerCreated, IReadOnlyList<TriggeredChangeItem> Items);

/// <summary>An adjustment <c>remove_budget_adjustments</c> removed, and what its line now plans from the current month.</summary>
public sealed record AdjustmentRemovalItem(Guid Id, Guid LineId, string Kind, IReadOnlyList<PlannedMonthItem> Months);

/// <summary>What a line has in the budget for a month.</summary>
public sealed record PlannedMonthItem(int Month, decimal Planned);

/// <summary>A member who can pay for a line.</summary>
public sealed record MemberItem(Guid UserId, string DisplayName);

/// <summary>A payslip as <c>list_payslips</c> answers it.</summary>
public sealed record PayslipItem(Guid Id, string Name, Guid OwnerId, PayslipNetPayItem NetPay, IReadOnlyList<PayslipLineItem> Lines);

/// <summary>A payslip's net pay line and its amount for each month.</summary>
public sealed record PayslipNetPayItem(Guid LineId, string Name, IReadOnlyList<PlannedMonthItem> Months);

/// <summary>A line of a payslip, with its kind.</summary>
public sealed record PayslipLineItem(Guid LineId, string Name, LineDirection Direction, PayslipKind? Kind);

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
    [Description("Lists a year's budget categories as a tree (two levels): each has an id, name, parentId (null at the root) and children. Call it before adding categories or lines to get IDs. Fails if the year has no budget: the budget must be created in Menlo first.")]
    public static async Task<IReadOnlyList<CategoryDto>> ListCategories(
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        await import.ListCategoriesAsync(year, cancellationToken);

    [McpServerTool(Name = "list_members", ReadOnly = true)]
    [Description("Lists the household members who have signed in to Menlo: userId and displayName. Only these can be payers or member beneficiaries of a line. Call it before add_line.")]
    public static async Task<IReadOnlyList<MemberItem>> ListMembers(MemberHandlers members, CancellationToken cancellationToken) =>
        [.. (await members.ListAsync(cancellationToken)).Select(m => new MemberItem(m.Id, m.DisplayName))];

    [McpServerTool(Name = "list_beneficiary_tags", ReadOnly = true)]
    [Description("Lists the beneficiary tags (id and name): named stand-ins for people who don't sign in to Menlo, such as a child. Call it before add_line to get tag IDs.")]
    public static async Task<IReadOnlyList<BeneficiaryTagDto>> ListBeneficiaryTags(BeneficiaryTagHandlers tags, CancellationToken cancellationToken) =>
        await tags.ListAsync(cancellationToken);

    [McpServerTool(Name = "add_category", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description("Adds a budget category to a year: at the root, or under a root category by passing its parentId (from list_categories). Only two levels exist. If a sibling with the same name (ignoring case and surrounding spaces) already exists, nothing is added and its id is returned with created=false, so an import can be run again.")]
    public static async Task<AddResult> AddCategory(
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The category's name.")] string name,
        [Description("The id of the root category to add it under. Leave out for a root category.")] Guid? parentId = null,
        CancellationToken cancellationToken = default) =>
        await import.AddCategoryAsync(year, name, parentId, cancellationToken);

    [McpServerTool(Name = "add_beneficiary_tag", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description("Adds a beneficiary tag: how to record a person who doesn't sign in to Menlo. If a tag with that name already exists (ignoring case), its id is returned with created=false.")]
    public static async Task<AddResult> AddBeneficiaryTag(
        BudgetImport import,
        [Description("The tag's name.")] string name,
        CancellationToken cancellationToken) =>
        await import.AddTagAsync(name, cancellationToken);

    [McpServerTool(Name = "add_line", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description("Adds a budget line to a lowest-level category (one with no children) of a year. direction is 'income' or 'expense'; lineType is 'fixed' (the same amount every month), 'variable' (spending that moves from month to month), 'provision' (a yearly amount set aside) or 'event' (amounts in months chosen in Menlo; commit_amounts, add_seasonal_variations and add_triggered_changes all refuse an event line, so its amounts can only be entered in the Menlo app). A line's type can't be changed afterwards, so use 'event' only for a line whose months a member will enter in the app. For an amount that applies in only some months, use 'variable' (or 'fixed'), commit a baseline of \"0\" with commit_amounts, and give the active months an amount with add_seasonal_variations (a percent of 0 stays 0). payers are members (userId from list_members) with whole-number percents that add up to 100. beneficiary is exactly one of { memberId }, { tagId } or { household: true }. canBeCut says whether the line may be suggested for cutting. If a line with the same name already exists in the category, it is returned as is (its other fields are not changed) with created=false. Amounts are not set here.")]
    public static async Task<AddResult> AddLine(
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The id of the lowest-level category, from list_categories.")] Guid categoryId,
        [Description("The line's name.")] string name,
        [Description("'income' or 'expense'.")] LineDirection direction,
        [Description("'fixed', 'variable', 'provision' or 'event'. An 'event' line has its amounts entered in the Menlo app only: the amount tools refuse it, and the type can't be changed later.")] LineType lineType,
        [Description("Who pays, with percents adding to 100.")] IReadOnlyList<PayerDto> payers,
        [Description("Who the line is for: { memberId } or { tagId } or { household: true }.")] BeneficiaryDto beneficiary,
        [Description("Whether the line may be suggested for cutting.")] bool canBeCut,
        CancellationToken cancellationToken) =>
        await import.AddLineAsync(
            year,
            new AddLineRequest(categoryId, name, direction, lineType, payers, beneficiary, canBeCut),
            cancellationToken);

    [McpServerTool(Name = "commit_amounts", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description("Call get_budget first to read the budget, and pass its version: if the budget has changed since (or version is missing), the call is refused with \"The budget changed since you read it. Call get_budget again.\" and nothing is saved. Commits each line's monthly amount from a month onwards (fromMonth 1 to 12), for any lines of the year in one call. Amounts are decimal strings in rands with at most two decimal places, such as \"2200.00\"; \"0\" ends a line from that month. A month before the current month is refused, and so is a call that names an 'event' line (event lines have amounts in chosen months, which this tool can't set); a refusal lists every refused line (and month) with its reason in one answer and saves nothing. When a line's amount differs between months, commit the first month's amounts and then commit the later month's amounts for just those lines (stacked commits): a line that is R2000 from January and R2200 from March is committed in January and again from March. Returns each line's recalculated months. It never marks a category as set up: the member does that in Menlo.")]
    public static async Task<IReadOnlyList<CommittedLineItem>> CommitAmounts(
        BudgetPlanHandlers plan,
        TimeProvider time,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The month the amounts start in, 1 to 12.")] int fromMonth,
        [Description("The amount for each line: { lineId, amount }. A line can be in the list once.")] IReadOnlyList<CommitChange> changes,
        [Description("Required: the budget's version from get_budget. If it is missing, or the budget has changed since, the call is refused and nothing is saved.")] string? version = null,
        CancellationToken cancellationToken = default)
    {
        if (changes is null || changes.Any(c => c is null))
        {
            throw new McpException("changes must list { lineId, amount } for each line.");
        }

        List<LineAmountDto> amounts = [.. changes.Select(c => new LineAmountDto(c.LineId, AmountParser.Parse(c.Amount)))];

        // A budget that has changed since it was read is refused first: what was read can't be trusted
        string current = await plan.GetVersionAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);
        if (string.IsNullOrWhiteSpace(version) || !string.Equals(current, version.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw BudgetImport.StaleVersionRefused();
        }

        List<RefusedItem> refused = await RefusalsAsync(plan, time, year, fromMonth, amounts, cancellationToken);
        if (refused.Count > 0)
        {
            throw BudgetImport.RefusedBatch(refused);
        }

        Result<CommitDto, BudgetError> committed = await plan.CommitAsync(
            year,
            new CommitRequest(fromMonth, amounts),
            cancellationToken,
            markSetUp: false,
            expectedVersion: current);
        if (committed.IsFailure)
        {
            throw committed.Error switch
            {
                BudgetNotFoundError => BudgetImport.NoBudget(year),
                BudgetChangedError => BudgetImport.StaleVersionRefused(),
                _ => BudgetImport.Refused(committed.Error),
            };
        }

        return [.. committed.Value.Lines.Select(l => new CommittedLineItem(l.LineId, [.. l.Months.Select(m => new PlannedMonthItem(m.Month, m.Amount))]))];
    }

    // Every refusal of the batch at once: an event line, a line the year doesn't have, and a month that is invalid or frozen
    private static async Task<List<RefusedItem>> RefusalsAsync(
        BudgetPlanHandlers plan,
        TimeProvider time,
        int year,
        int fromMonth,
        List<LineAmountDto> amounts,
        CancellationToken cancellationToken)
    {
        PlanDto budget = await plan.GetAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);
        Dictionary<Guid, PlanLineDto> known = budget.Categories.SelectMany(c => c.Lines).ToDictionary(l => l.Id);

        string? monthReason = null;
        if (fromMonth is < 1 or > 12)
        {
            monthReason = $"Month {fromMonth} is not valid; use 1 to 12.";
        }
        else if (BudgetCalendar.StateOf(year, fromMonth, BudgetCalendar.CurrentMonth(time.GetUtcNow())) == BudgetMonthState.Frozen)
        {
            monthReason = $"Month {fromMonth} is before the current month. Use the current month or later.";
        }

        List<RefusedItem> refused = [];
        foreach (LineAmountDto amount in amounts)
        {
            if (!known.TryGetValue(amount.LineId, out PlanLineDto? line))
            {
                refused.Add(new RefusedItem(amount.LineId, null, "No such line in this year's budget. Use ids from get_budget or add_line for this year."));
            }
            else if (line.LineType == LineType.Event)
            {
                refused.Add(new RefusedItem(
                    amount.LineId,
                    null,
                    $"{line.Name} is an 'event' line. Event lines have amounts in chosen months, and commit_amounts only sets the monthly amount of fixed, variable and provision lines. Its type can't be changed and it can't be added again as another type, so remove it from changes and set its amounts in the Menlo app."));
            }

            if (monthReason is not null)
            {
                refused.Add(new RefusedItem(amount.LineId, fromMonth, monthReason));
            }
        }

        if (monthReason is not null && amounts.Count == 0)
        {
            refused.Add(new RefusedItem(null, fromMonth, monthReason));
        }

        return refused;
    }

    [McpServerTool(Name = "add_seasonal_variations", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description("Call get_budget first to read the budget, and pass its version: if the budget has changed since (or version is missing), the call is refused with \"The budget changed since you read it. Call get_budget again.\" and nothing is saved. Use it for a line whose amount differs from its monthly amount in only some months, such as +25% in June to August or +R300 in December: it raises or lowers the line in those months only and leaves the other months as they are. Use commit_amounts instead for an amount that changes from a month onwards, and do not use this for an 'event' line (event lines have amounts in chosen months, which this tool can't set). Each item is { lineId, months, percent | amount }: months are 1 to 12 with none twice; give exactly one of percent (a number such as 25 for +25%, not below -100) or amount (a decimal string in rands with at most two decimal places, negative for a fall, such as \"300.00\" or \"-150.00\"). Months before the current month are left alone: a variation naming them applies to its open months only, and an item whose months are all before the current month is refused. A different rate on the same months is added and stacks on the line; an item that has the same months and the same rate as a variation already on the line is skipped with created=false, so a repeated call adds nothing. A refusal lists every refused item (the line and the reason) in one answer and saves nothing, even for the items that were fine. Answers each item, in order, with the variation's id, created, and each month the line now has from the current month (months).")]
    public static async Task<IReadOnlyList<SeasonalVariationItem>> AddSeasonalVariations(
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The variations to add: { lineId, months, percent | amount }.")] IReadOnlyList<SeasonalVariationChange> items,
        [Description("Required: the budget's version from get_budget. If it is missing, or the budget has changed since, the call is refused and nothing is saved.")] string? version = null,
        CancellationToken cancellationToken = default)
    {
        if (items is null || items.Any(i => i is null))
        {
            throw new McpException("items must list { lineId, months, percent | amount } for each variation.");
        }

        // An amount that can't be read is refused with the rest of the batch, not alone: its item is sent with no rate
        // so the domain refuses it too and nothing is saved
        Dictionary<int, string> unreadable = [];
        List<SeasonalVariationBatchItem> batch = [];
        for (int index = 0; index < items.Count; index++)
        {
            SeasonalVariationChange item = items[index];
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

            batch.Add(new SeasonalVariationBatchItem(item.LineId, new SeasonalVariationRequest(item.Months, percent, amount)));
        }

        Result<IReadOnlyList<SeasonalVariationBatchResult>, BudgetError> added = await plan.AddSeasonalVariationsAsync(
            year,
            batch,
            version ?? string.Empty,
            cancellationToken);
        if (added.IsFailure)
        {
            throw added.Error switch
            {
                BudgetNotFoundError => BudgetImport.NoBudget(year),
                BudgetChangedError => BudgetImport.StaleVersionRefused(),
                SeasonalVariationsRefusedError batchRefused => BudgetImport.RefusedBatch(
                    [.. ReasonsFor(items, unreadable, batchRefused.Refusals)]),
                _ => BudgetImport.Refused(added.Error),
            };
        }

        return [.. added.Value.Select(r => new SeasonalVariationItem(
            r.Variation.Id,
            r.Variation.LineId,
            r.Created,
            [.. r.Variation.PlannedMonths.Select(m => new PlannedMonthItem(m.Month, m.Amount))]))];
    }

    // The refusals of the batch in the order of its items: an amount that couldn't be read, or what the domain refused
    private static IEnumerable<RefusedItem> ReasonsFor(
        IReadOnlyList<SeasonalVariationChange> items,
        Dictionary<int, string> unreadable,
        IReadOnlyList<SeasonalVariationRefusal> domain)
    {
        for (int index = 0; index < items.Count; index++)
        {
            if (unreadable.TryGetValue(index, out string? reason))
            {
                yield return new RefusedItem(items[index].LineId, null, reason);
            }
            else if (domain.FirstOrDefault(d => d.Index == index) is { } refusal)
            {
                yield return new RefusedItem(refusal.LineId, null, ReasonFor(refusal.Error));
            }
        }
    }

    private static string ReasonFor(BudgetError error) => error switch
    {
        LineNotFoundError => "No such line in this year's budget. Use ids from get_budget or add_line for this year.",
        SeasonalVariationMonthsFrozenError => $"{error.Message} Every month named is before the current month.",
        InvalidSeasonalVariationError => error.Message,
        InvalidMonthError e => $"Month {e.Month} is not valid; use 1 to 12.",
        _ => error.Message,
    };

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
        LineNotFoundError => "No such line in this year's budget. Use ids from get_budget or add_line for this year.",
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

/// <summary>The amount a line is committed at.</summary>
public sealed record CommitChange(Guid LineId, string Amount);

/// <summary>One variation of a seasonal variation batch: <c>{ lineId, months, percent | amount }</c>.</summary>
public sealed record SeasonalVariationChange(Guid LineId, IReadOnlyList<int>? Months, decimal? Percent, string? Amount);

/// <summary>A seasonal variation a call answered with, and what its line now plans from the current month.</summary>
public sealed record SeasonalVariationItem(Guid Id, Guid LineId, bool Created, IReadOnlyList<PlannedMonthItem> Months);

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

/// <summary>A line's recalculated months after a commit.</summary>
public sealed record CommittedLineItem(Guid LineId, IReadOnlyList<PlannedMonthItem> Months);

/// <summary>What a line has in the budget for a month.</summary>
public sealed record PlannedMonthItem(int Month, decimal Planned);

/// <summary>A member who can pay for a line.</summary>
public sealed record MemberItem(Guid UserId, string DisplayName);

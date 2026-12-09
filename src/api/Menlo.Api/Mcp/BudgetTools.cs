using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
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
    [Description("Adds a budget line to a lowest-level category (one with no children) of a year. direction is 'income' or 'expense'; lineType is 'fixed', 'variable', 'provision' or 'event'. payers are members (userId from list_members) with whole-number percents that add up to 100. beneficiary is exactly one of { memberId }, { tagId } or { household: true }. canBeCut says whether the line may be suggested for cutting. If a line with the same name already exists in the category, it is returned as is (its other fields are not changed) with created=false. Amounts are not set here.")]
    public static async Task<AddResult> AddLine(
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The id of the lowest-level category, from list_categories.")] Guid categoryId,
        [Description("The line's name.")] string name,
        [Description("'income' or 'expense'.")] LineDirection direction,
        [Description("'fixed', 'variable', 'provision' or 'event'.")] LineType lineType,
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
                    $"{line.Name} is an 'event' line. Event lines have amounts in chosen months, and commit_amounts only sets the monthly amount of fixed, variable and provision lines. Remove it from changes, set its amounts in Menlo, or add the line again as 'variable' with the amount in its month and \"0\" from the next month."));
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

/// <summary>A line's recalculated months after a commit.</summary>
public sealed record CommittedLineItem(Guid LineId, IReadOnlyList<PlannedMonthItem> Months);

/// <summary>What a line has in the budget for a month.</summary>
public sealed record PlannedMonthItem(int Month, decimal Planned);

/// <summary>A member who can pay for a line.</summary>
public sealed record MemberItem(Guid UserId, string DisplayName);

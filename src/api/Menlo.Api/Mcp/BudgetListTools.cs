using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace Menlo.Api.Mcp;

/// <summary>
/// The tools that change the budget with a list of items, as the member who signed in. Each follows the list
/// convention of <see cref="ToolList"/>: items are checked one by one, the accepted ones are saved together, and the
/// answer says what became of each item and carries the budget's new version.
/// </summary>
[McpServerToolType]
public sealed class BudgetListTools
{
    private const string Convention =
        "Call get_budget first and pass its version; every answer carries the budget's new version, so the next call can use it without reading again. " +
        "The items are checked one by one: accepted items are saved together, and a refused item changes nothing and comes back with its position (counting from 0), what it names and a reason, so fix those and send them again. " +
        "If version is missing or the budget has changed since, the whole call is refused and nothing is saved. ";

    private const string VersionHelp = "Required: the budget's version from get_budget, or from the last answer. If it is missing, or the budget has changed since, the call is refused and nothing is saved.";

    [McpServerTool(Name = "add_categories", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Adds budget categories to a year, each at the root or under a root category (parentId, from list_categories, or from an earlier answer). Only two levels exist, and a category that has lines can't have subcategories. A category whose name already exists among its siblings (ignoring case and surrounding spaces) is not added again: its id is returned with created=false, so an import can be run again. A subcategory can be added under a root added earlier in the same list.")]
    public static async Task<ListAnswer> AddCategories(
        ToolList list,
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The categories to add: { name, parentId? }. Leave parentId out for a root category.")] IReadOnlyList<AddCategoryItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<AddResult, BudgetError> added = await import.AddCategoryAsync(year, item.Name, item.ParentId, cancellationToken);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id, item.Name?.Trim(), added.Value.Created)
                : ItemAnswer.Refused(position, item.ParentId, item.Name, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "change_categories", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Renames categories, moves them, or both; a category keeps its id and its lines. Give name to rename, parentId to move it under another root category, or toRoot=true to make it a root category. A category with subcategories can only stay at the root, a root can't be moved under a category that has lines, and names must stay unique among siblings (ignoring case).")]
    public static async Task<ListAnswer> ChangeCategories(
        ToolList list,
        BudgetHandlers budgets,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The changes: { categoryId, name?, parentId?, toRoot? }. Give at least one of name, parentId or toRoot (not both parentId and toRoot).")] IReadOnlyList<ChangeCategoryItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            if (item.Name is null && item.ParentId is null && item.ToRoot is not true)
            {
                return ItemAnswer.Refused(position, item.CategoryId, null, "Nothing to change: give a name, a parentId, or toRoot=true.");
            }

            if (item.ParentId is not null && item.ToRoot is true)
            {
                return ItemAnswer.Refused(position, item.CategoryId, item.Name, "Give either parentId or toRoot, not both.");
            }

            Result<CategoryDto, BudgetError> changed = await budgets.UpdateCategoryAsync(
                year,
                item.CategoryId,
                item.Name,
                move: item.ParentId is not null || item.ToRoot is true,
                item.ParentId,
                cancellationToken,
                save: false);
            return changed.IsSuccess
                ? ItemAnswer.Ok(position, changed.Value.Id, changed.Value.Name)
                : ItemAnswer.Refused(position, item.CategoryId, item.Name, changed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_categories", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes categories for good. Only an empty category can go: one with no subcategories and no lines, so remove its lines first (remove_lines in an earlier call) and remove subcategories before their root.")]
    public static async Task<ListAnswer> RemoveCategories(
        ToolList list,
        BudgetHandlers budgets,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the categories to remove, from list_categories.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (categoryId, position) =>
        {
            UnitResult<BudgetError> removed = await budgets.RemoveCategoryAsync(year, categoryId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, categoryId)
                : ItemAnswer.Refused(position, categoryId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "add_beneficiary_tags", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Adds beneficiary tags: how to record people who don't sign in to Menlo, such as a child. Tags belong to the household, not to a year, and year is only the budget the version is read from. A tag whose name already exists (ignoring case) is not added again: its id is returned with created=false.")]
    public static async Task<ListAnswer> AddBeneficiaryTags(
        ToolList list,
        BudgetImport import,
        [Description("The calendar year of the budget the version is from, e.g. 2027.")] int year,
        [Description("The tags to add: { name }.")] IReadOnlyList<TagNameItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<AddResult, BudgetError> added = await import.AddTagAsync(item.Name, cancellationToken);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id, item.Name?.Trim(), added.Value.Created)
                : ItemAnswer.Refused(position, null, item.Name, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "rename_beneficiary_tags", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Renames beneficiary tags (from list_beneficiary_tags). A tag keeps its id, so every line that uses it follows. The new name can't be one another tag has (ignoring case). A tag can be in the list once. Tags belong to the household, not to a year, and year is only the budget the version is read from.")]
    public static async Task<ListAnswer> RenameBeneficiaryTags(
        ToolList list,
        BeneficiaryTagHandlers tags,
        [Description("The calendar year of the budget the version is from, e.g. 2027.")] int year,
        [Description("The renames: { tagId, name }.")] IReadOnlyList<RenameTagItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default)
    {
        HashSet<Guid> seen = [];
        return await list.RunAsync(year, version, items, async (item, position) =>
        {
            if (!seen.Add(item.TagId))
            {
                return ItemAnswer.Refused(position, item.TagId, item.Name, "This tag is in the list more than once. Rename it once.");
            }

            Result<BeneficiaryTagDto, BudgetError> renamed = await tags.RenameAsync(item.TagId, item.Name, cancellationToken, save: false);
            return renamed.IsSuccess
                ? ItemAnswer.Ok(position, renamed.Value.Id, renamed.Value.Name)
                : ItemAnswer.Refused(position, item.TagId, item.Name, renamed.Error);
        }, cancellationToken);
    }

    [McpServerTool(Name = "add_rental_units", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Adds rental units: the parts of the property the household lets to a tenant. Rental units belong to the household, not to a year, and year is only the budget the version is read from. A unit whose name already exists (ignoring case) is not added again: its id is returned with created=false. Tie an income line to a unit with rentalUnitId in add_lines, and give a unit a share of an expense line with set_rental_shares.")]
    public static async Task<ListAnswer> AddRentalUnits(
        ToolList list,
        BudgetImport import,
        [Description("The calendar year of the budget the version is from, e.g. 2027.")] int year,
        [Description("The rental units to add: { name }.")] IReadOnlyList<RentalUnitNameItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<AddResult, BudgetError> added = await import.AddRentalUnitAsync(item.Name, cancellationToken);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id, item.Name?.Trim(), added.Value.Created)
                : ItemAnswer.Refused(position, null, item.Name, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "rename_rental_units", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Renames rental units (from list_rental_units). A unit keeps its id, so its income lines and shares follow. The new name can't be one another unit has (ignoring case). A unit can be in the list once. Rental units belong to the household, not to a year, and year is only the budget the version is read from.")]
    public static async Task<ListAnswer> RenameRentalUnits(
        ToolList list,
        RentalUnitHandlers rentalUnits,
        [Description("The calendar year of the budget the version is from, e.g. 2027.")] int year,
        [Description("The renames: { rentalUnitId, name }.")] IReadOnlyList<RenameRentalUnitItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default)
    {
        HashSet<Guid> seen = [];
        return await list.RunAsync(year, version, items, async (item, position) =>
        {
            if (!seen.Add(item.RentalUnitId))
            {
                return ItemAnswer.Refused(position, item.RentalUnitId, item.Name, "This rental unit is in the list more than once. Rename it once.");
            }

            if (item.Name is null)
            {
                return ItemAnswer.Refused(position, item.RentalUnitId, null, "Give the rental unit's new name.");
            }

            Result<RentalUnitDto, BudgetError> renamed = await rentalUnits.UpdateAsync(item.RentalUnitId, item.Name, cancellationToken, save: false);
            return renamed.IsSuccess
                ? ItemAnswer.Ok(position, renamed.Value.Id, renamed.Value.Name)
                : ItemAnswer.Refused(position, item.RentalUnitId, item.Name, renamed.Error);
        }, cancellationToken);
    }

    [McpServerTool(Name = "set_rental_shares", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Sets the share of an expense line that belongs to a rental unit (rentalUnitId, from list_rental_units or add_rental_units), from a month onwards (fromMonth 1 to 12, not before the current month). percent is 0 to 100 and a percent of 0 ends the unit's share from that month. The units that share a line can't have more than 100 percent of it between them from any month. Only an expense line can have shares; an income line is tied to a unit with rentalUnitId in add_lines. A share changes no amount of the line. An item names one line, one unit and one month, so the same line and unit can be in the list again for a later month.")]
    public static async Task<ListAnswer> SetRentalShares(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The shares: { lineId, rentalUnitId, percent, fromMonth }.")] IReadOnlyList<RentalShareItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<RentalShareDto, BudgetError> set = await plan.SetRentalShareAsync(
                year,
                item.LineId,
                new RentalShareRequest(item.RentalUnitId, item.Percent, item.FromMonth),
                cancellationToken,
                save: false);
            return set.IsSuccess
                ? ItemAnswer.Ok(position, item.LineId)
                : ItemAnswer.Refused(position, item.LineId, null, set.Error);
        }, cancellationToken);

    [McpServerTool(Name = "add_payslips", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Adds payslips, each for a member who has signed in (ownerId, from list_members). A payslip is made with its net pay line, called '<name> net pay', an income line whose amounts Menlo works out from the payslip's lines, so don't commit amounts to it. Its lines are added with add_lines and then joined to the payslip with change_lines (payslipId and payslipKind). categoryId is a lowest-level category for the net pay; leave it out to use the root category 'Payslips', which is made when the budget has none. A member can't have two payslips of the same name (ignoring case); that item is refused. The answer's id is the payslip's id.")]
    public static async Task<ListAnswer> AddPayslips(
        ToolList list,
        PayslipHandlers payslips,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The payslips to add: { ownerId, name, categoryId? }. ownerId is a member's userId from list_members.")] IReadOnlyList<AddPayslipItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<PayslipDto, BudgetError> added = await payslips.AddAsync(
                year,
                new CreatePayslipRequest(item.OwnerId, item.Name, item.CategoryId),
                cancellationToken,
                save: false);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id, added.Value.Name, created: true)
                : ItemAnswer.Refused(position, null, item.Name, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "rename_payslips", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Renames payslips (from list_payslips). A payslip keeps its id, its lines and its net pay line, which is renamed to '<name> net pay'. A member can't have two payslips of the same name (ignoring case). A payslip can be in the list once.")]
    public static async Task<ListAnswer> RenamePayslips(
        ToolList list,
        PayslipHandlers payslips,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The renames: { payslipId, name }.")] IReadOnlyList<RenamePayslipItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default)
    {
        HashSet<Guid> seen = [];
        return await list.RunAsync(year, version, items, async (item, position) =>
        {
            if (!seen.Add(item.PayslipId))
            {
                return ItemAnswer.Refused(position, item.PayslipId, item.Name, "This payslip is in the list more than once. Rename it once.");
            }

            if (item.Name is null)
            {
                return ItemAnswer.Refused(position, item.PayslipId, null, "Give the payslip's new name.");
            }

            Result<PayslipDto, BudgetError> renamed = await payslips.UpdateAsync(year, item.PayslipId, new UpdatePayslipRequest(item.Name), cancellationToken, save: false);
            return renamed.IsSuccess
                ? ItemAnswer.Ok(position, renamed.Value.Id, renamed.Value.Name)
                : ItemAnswer.Refused(position, item.PayslipId, item.Name, renamed.Error);
        }, cancellationToken);
    }

    [McpServerTool(Name = "remove_payslips", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes payslips for good, with their net pay lines. A payslip that still has lines can't be removed: remove those lines first (remove_lines in an earlier call). One whose net pay has payments, or an amount in a month that is already frozen, can't be removed either.")]
    public static async Task<ListAnswer> RemovePayslips(
        ToolList list,
        PayslipHandlers payslips,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the payslips to remove, from list_payslips.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (payslipId, position) =>
        {
            UnitResult<BudgetError> removed = await payslips.RemoveAsync(year, payslipId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, payslipId)
                : ItemAnswer.Refused(position, payslipId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "add_lines", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Adds budget lines, each to a lowest-level category (one with no children) of a year. direction is 'income' or 'expense'; lineType is 'fixed' (the same amount every month), 'variable' (spending that moves from month to month), 'provision' (a yearly amount set aside) or 'event' (amounts in months chosen in Menlo; commit_amounts, add_seasonal_variations and add_triggered_changes all refuse an event line, so its amounts can only be entered in the Menlo app). Use 'event' only for a line whose months a member will enter in the app. For an amount that applies in only some months, use 'variable' (or 'fixed'), commit a baseline of \"0\" with commit_amounts, and give the active months an amount with add_seasonal_variations (a percent of 0 stays 0). payers are members (userId from list_members) with whole-number percents that add up to 100. beneficiary is exactly one of { memberId }, { tagId } or { household: true }; add_beneficiary_tags first for a person who doesn't sign in. canBeCut says whether the line may be suggested for cutting. rentalUnitId (from list_rental_units or add_rental_units) ties an income line to a rental unit, for rent and utility recovery; only an income line can be. If a line with the same name already exists in the category, it is returned as is (its other fields are not changed) with created=false. Amounts are not set here.")]
    public static async Task<ListAnswer> AddLines(
        ToolList list,
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The lines to add: { categoryId, name, direction, lineType, payers: [{ userId, percent }], beneficiary, canBeCut, rentalUnitId? }. categoryId is a lowest-level category from list_categories.")] IReadOnlyList<AddLineItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<AddResult, BudgetError> added = await import.AddLineAsync(
                year,
                new AddLineRequest(item.CategoryId, item.Name, item.Direction, item.LineType, item.Payers, item.Beneficiary, item.CanBeCut, item.RentalUnitId),
                cancellationToken);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id, item.Name?.Trim(), added.Value.Created)
                : ItemAnswer.Refused(position, null, item.Name, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "change_lines", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Changes budget lines: rename them (name), move them to another lowest-level category (categoryId), change how they are judged (lineType: 'fixed', 'variable', 'provision' or 'event'), whether they may be suggested for cutting (canBeCut), or make them part of a payslip (payslipId, from list_payslips or an earlier answer) with the kind they have on it (payslipKind: 'earning', 'companyContribution', 'deductionBeforeTax', 'tax' or 'deductionAfterTax'). A payslip line takes no payments, can't be tied to a rental unit, and can't leave its payslip, only move to another one; a payslip's own net pay line is never one of its lines. What an item leaves out stays as it is. A line keeps its id and its amounts. A line's direction (income or expense), payers and beneficiary are not changed here.")]
    public static async Task<ListAnswer> ChangeLines(
        ToolList list,
        BudgetLineHandlers lines,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The changes: { lineId, name?, categoryId?, lineType?, canBeCut?, payslipId?, payslipKind? }. Give at least one of name, categoryId, lineType, canBeCut or payslipId with payslipKind.")] IReadOnlyList<ChangeLineItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            if (item.Name is null && item.CategoryId is null && item.LineType is null && item.CanBeCut is null && item.PayslipId is null && item.PayslipKind is null)
            {
                return ItemAnswer.Refused(position, item.LineId, null, "Nothing to change: give a name, a categoryId, a lineType, canBeCut, or a payslipId with its payslipKind.");
            }

            if (item.PayslipId is null != item.PayslipKind is null)
            {
                return ItemAnswer.Refused(position, item.LineId, item.Name, "Give payslipId and payslipKind together: a payslip line needs both its payslip and its kind.");
            }

            Result<LineDto, BudgetError> changed = await lines.EditLineAsync(
                year,
                item.LineId,
                new EditLineRequest(item.CategoryId, item.Name, item.LineType, CanBeCut: item.CanBeCut, PayslipId: item.PayslipId, PayslipKind: item.PayslipKind),
                cancellationToken,
                save: false);
            return changed.IsSuccess
                ? ItemAnswer.Ok(position, changed.Value.Id, changed.Value.Name)
                : ItemAnswer.Refused(position, item.LineId, item.Name, changed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_lines", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes budget lines for good, with their amounts. A line with payments, or with an amount in a month that is already frozen, can't be removed: end it instead by committing \"0\" from the current month with commit_amounts.")]
    public static async Task<ListAnswer> RemoveLines(
        ToolList list,
        BudgetLineHandlers lines,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the lines to remove, from get_budget.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (lineId, position) =>
        {
            UnitResult<BudgetError> removed = await lines.RemoveLineAsync(year, lineId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, lineId)
                : ItemAnswer.Refused(position, lineId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "commit_amounts", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Commits each line's monthly amount from a month onwards (fromMonth 1 to 12), for any lines of the year in one call. Amounts are decimal strings in rands with at most two decimal places, such as \"2200.00\"; \"0\" ends a line from that month. A month before the current month refuses every item, and so does an 'event' line (event lines have amounts in chosen months, which this tool can't set) for that item alone. A line can be in the list once. When a line's amount differs between months, commit the first month's amounts and then commit the later month's amounts for just those lines (stacked commits): a line that is R2000 from January and R2200 from March is committed in January and again from March. Each accepted item answers the line's recalculated months. It never marks a category as set up: the member does that in Menlo.")]
    public static async Task<ListAnswer> CommitAmounts(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The month the amounts start in, 1 to 12.")] int fromMonth,
        [Description("The amount for each line: { lineId, amount }. A line can be in the list once.")] IReadOnlyList<CommitChange> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default)
    {
        Dictionary<Guid, PlanLineDto>? known = null;
        HashSet<Guid> seen = [];
        return await list.RunAsync(year, version, items, async (item, position) =>
        {
            known ??= (await plan.GetAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year))
                .Categories.SelectMany(c => c.Lines).ToDictionary(l => l.Id);

            if (!known.TryGetValue(item.LineId, out PlanLineDto? line))
            {
                return ItemAnswer.Refused(position, item.LineId, null, ToolList.Reason(new LineNotFoundError(new LineId(item.LineId))));
            }

            if (line.LineType == LineType.Event)
            {
                return ItemAnswer.Refused(
                    position,
                    item.LineId,
                    line.Name,
                    $"{line.Name} is an 'event' line. Event lines have amounts in chosen months, and commit_amounts only sets the monthly amount of fixed, variable and provision lines. Its type can't be changed and it can't be added again as another type, so remove it from items and set its amounts in the Menlo app.");
            }

            if (!seen.Add(item.LineId))
            {
                return ItemAnswer.Refused(position, item.LineId, line.Name, "This line is in the list more than once. Commit it once.");
            }

            decimal amount;
            try
            {
                amount = AmountParser.Parse(item.Amount);
            }
            catch (McpException exception)
            {
                return ItemAnswer.Refused(position, item.LineId, line.Name, exception.Message);
            }

            Result<CommitDto, BudgetError> committed = await plan.CommitAsync(
                year,
                new CommitRequest(fromMonth, [new LineAmountDto(item.LineId, amount)]),
                cancellationToken,
                markSetUp: false,
                save: false);
            return committed.IsSuccess
                ? ItemAnswer.Ok(position, item.LineId, line.Name, months: [.. committed.Value.Lines.Single().Months.Select(m => new PlannedMonthItem(m.Month, m.Amount))])
                : ItemAnswer.Refused(position, item.LineId, line.Name, committed.Error);
        }, cancellationToken);
    }

    [McpServerTool(Name = "add_seasonal_variations", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Use it for a line whose amount differs from its monthly amount in only some months, such as +25% in June to August or +R300 in December: it raises or lowers the line in those months only and leaves the other months as they are. Use commit_amounts instead for an amount that changes from a month onwards, and do not use this for an 'event' line (event lines have amounts in chosen months, which this tool can't set). Each item is { lineId, months, percent | amount }: months are 1 to 12 with none twice; give exactly one of percent (a number such as 25 for +25%, not below -100) or amount (a decimal string in rands with at most two decimal places, negative for a fall, such as \"300.00\" or \"-150.00\"). Months before the current month are left alone: a variation naming them applies to its open months only, and an item whose months are all before the current month is refused. A different rate on the same months is added and stacks on the line; an item that has the same months and the same rate as a variation already on the line is skipped with created=false, so a repeated call adds nothing. Each accepted item answers the variation's id, created, and each month the line now has from the current month (months).")]
    public static async Task<ListAnswer> AddSeasonalVariations(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The variations to add: { lineId, months, percent | amount }.")] IReadOnlyList<SeasonalVariationChange> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            decimal? amount = null;
            if (item.Amount is not null)
            {
                try
                {
                    amount = AmountParser.ParseSigned(item.Amount);
                }
                catch (McpException exception)
                {
                    return ItemAnswer.Refused(position, item.LineId, null, exception.Message);
                }

                if (!Money.IsStorable(amount.Value))
                {
                    return ItemAnswer.Refused(position, item.LineId, null, $"'{item.Amount}' is too large an amount.");
                }
            }

            Result<SeasonalVariationBatchResult, BudgetError> added = await plan.AddSeasonalVariationToBatchAsync(
                year,
                new SeasonalVariationBatchItem(item.LineId, new SeasonalVariationRequest(item.Months, item.Percent, amount)),
                cancellationToken);
            return added.IsSuccess
                ? ItemAnswer.Ok(
                    position,
                    added.Value.Variation.Id,
                    created: added.Value.Created,
                    months: [.. added.Value.Variation.PlannedMonths.Select(m => new PlannedMonthItem(m.Month, m.Amount))])
                : ItemAnswer.Refused(position, item.LineId, null, added.Error);
        }, cancellationToken);
}

/// <summary>One category of an <c>add_categories</c> list: <c>{ name, parentId? }</c>.</summary>
public sealed record AddCategoryItem(
    [property: Description("The category's name.")] string? Name,
    [property: Description("The id of the root category to add it under. Leave out for a root category.")] Guid? ParentId = null);

/// <summary>One change of a <c>change_categories</c> list: <c>{ categoryId, name?, parentId?, toRoot? }</c>.</summary>
public sealed record ChangeCategoryItem(
    [property: Description("The category to change, from list_categories.")] Guid CategoryId,
    [property: Description("The new name. Leave out to keep it.")] string? Name = null,
    [property: Description("The root category to move it under. Leave out to keep its place.")] Guid? ParentId = null,
    [property: Description("True to make it a root category.")] bool? ToRoot = null);

/// <summary>One tag of an <c>add_beneficiary_tags</c> list: <c>{ name }</c>.</summary>
public sealed record TagNameItem([property: Description("The tag's name.")] string? Name);

/// <summary>One rename of a <c>rename_beneficiary_tags</c> list: <c>{ tagId, name }</c>.</summary>
public sealed record RenameTagItem(
    [property: Description("The tag to rename, from list_beneficiary_tags.")] Guid TagId,
    [property: Description("The tag's new name.")] string? Name);

/// <summary>One payslip of an <c>add_payslips</c> list: <c>{ ownerId, name, categoryId? }</c>.</summary>
public sealed record AddPayslipItem(
    [property: Description("The member the payslip belongs to: a userId from list_members.")] Guid OwnerId,
    [property: Description("The payslip's name, such as 'Main job'.")] string? Name,
    [property: Description("The lowest-level category for its net pay line. Leave out to use the root category 'Payslips'.")] Guid? CategoryId = null);

/// <summary>One rename of a <c>rename_payslips</c> list: <c>{ payslipId, name }</c>.</summary>
public sealed record RenamePayslipItem(
    [property: Description("The payslip to rename, from list_payslips.")] Guid PayslipId,
    [property: Description("The payslip's new name.")] string? Name);

/// <summary>One line of an <c>add_lines</c> list.</summary>
public sealed record AddLineItem(
    [property: Description("The id of the lowest-level category, from list_categories.")] Guid CategoryId,
    [property: Description("The line's name.")] string? Name,
    [property: Description("'income' or 'expense'.")] LineDirection? Direction,
    [property: Description("'fixed', 'variable', 'provision' or 'event'. An 'event' line has its amounts entered in the Menlo app only: the amount tools refuse it, and the type can't be changed later.")] LineType? LineType,
    [property: Description("Who pays, with percents adding to 100.")] IReadOnlyList<PayerDto>? Payers,
    [property: Description("Who the line is for: { memberId } or { tagId } or { household: true }.")] BeneficiaryDto? Beneficiary,
    [property: Description("Whether the line may be suggested for cutting.")] bool CanBeCut = false,
    [property: Description("The rental unit an income line belongs to, from list_rental_units. Leave out for a line that isn't one.")] Guid? RentalUnitId = null);

/// <summary>One rental unit of an <c>add_rental_units</c> list.</summary>
public sealed record RentalUnitNameItem([property: Description("The rental unit's name.")] string? Name);

/// <summary>One rename of a <c>rename_rental_units</c> list.</summary>
public sealed record RenameRentalUnitItem(
    [property: Description("The rental unit, from list_rental_units.")] Guid RentalUnitId,
    [property: Description("The rental unit's new name.")] string? Name);

/// <summary>One share of a <c>set_rental_shares</c> list.</summary>
public sealed record RentalShareItem(
    [property: Description("The expense line, from get_budget.")] Guid LineId,
    [property: Description("The rental unit, from list_rental_units.")] Guid RentalUnitId,
    [property: Description("The unit's share of the line, 0 to 100. 0 ends its share.")] decimal Percent,
    [property: Description("The month, 1 to 12, the share starts in.")] int FromMonth);

/// <summary>One change of a <c>change_lines</c> list: <c>{ lineId, name?, categoryId?, lineType?, canBeCut?, payslipId?, payslipKind? }</c>.</summary>
public sealed record ChangeLineItem(
    [property: Description("The line to change, from get_budget.")] Guid LineId,
    [property: Description("The line's new name. Leave out to keep it.")] string? Name = null,
    [property: Description("The lowest-level category to move the line to. Leave out to keep it where it is.")] Guid? CategoryId = null,
    [property: Description("'fixed', 'variable', 'provision' or 'event'. Leave out to keep it.")] LineType? LineType = null,
    [property: Description("Whether the line may be suggested for cutting. Leave out to keep it.")] bool? CanBeCut = null,
    [property: Description("The payslip to make the line part of, from list_payslips. Give it with payslipKind. Leave out to keep it.")] Guid? PayslipId = null,
    [property: Description("What the line is on its payslip: 'earning', 'companyContribution', 'deductionBeforeTax', 'tax' or 'deductionAfterTax'. Give it with payslipId.")] PayslipKind? PayslipKind = null);

/// <summary>The amount a line is committed at.</summary>
public sealed record CommitChange(
    [property: Description("The line, from get_budget.")] Guid LineId,
    [property: Description("The monthly amount in rands as a decimal string, such as \"2200.00\".")] string? Amount);

/// <summary>One variation of an <c>add_seasonal_variations</c> list: <c>{ lineId, months, percent | amount }</c>.</summary>
public sealed record SeasonalVariationChange(
    [property: Description("The line, from get_budget.")] Guid LineId,
    [property: Description("The months it applies to, each 1 to 12.")] IReadOnlyList<int>? Months,
    [property: Description("A percentage such as 25 for +25%, not below -100. Give this or amount.")] decimal? Percent,
    [property: Description("An amount in rands as a decimal string, negative for a fall. Give this or percent.")] string? Amount);

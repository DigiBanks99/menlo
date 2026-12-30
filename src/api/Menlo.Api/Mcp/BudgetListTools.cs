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
    [Description(Convention + "Adds payslips, each for a member who has signed in (ownerId, from list_members). A payslip is made with its net pay line, called '<name> net pay', an income line whose amounts Menlo works out from the payslip's lines, so don't commit amounts to it. Its lines are added with add_lines and then joined to the payslip with change_lines (payslipId and payslipKind). categoryId is a lowest-level category for the net pay; leave it out to put it with the other payslips' net pay (the category holding the most of them), or, for the budget's first payslip, in the root category 'Payslips', which is made when the budget has none. A member can't have two payslips of the same name (ignoring case); that item is refused. The answer's id is the payslip's id.")]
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
    [Description(Convention + "Adds budget lines, each to a lowest-level category (one with no children) of a year. direction is 'income' or 'expense'; lineType is 'fixed' (the same amount every month), 'variable' (spending that moves from month to month), 'provision' (a yearly amount set aside) or 'event' (amounts in chosen months only, set with set_event_amounts; commit_amounts, add_seasonal_variations and add_conditional_changes don't apply to an event line). Use 'event' for a line that has an amount in only a few chosen months, such as a yearly service. For an amount that applies in only some months, use 'variable' (or 'fixed'), commit a baseline of \"0\" with commit_amounts, and give the active months an amount with add_seasonal_variations (a percent of 0 stays 0). payers are members (userId from list_members) with whole-number percents that add up to 100. beneficiary is exactly one of { memberId }, { tagId } or { household: true }; add_beneficiary_tags first for a person who doesn't sign in. canBeCut says whether the line may be suggested for cutting. rentalUnitId (from list_rental_units or add_rental_units) ties an income line to a rental unit, for rent and utility recovery; only an income line can be. If a line with the same name already exists in the category, it is returned as is (its other fields are not changed) with created=false. Amounts are not set here.")]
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
    [Description(Convention + "Changes budget lines: rename them (name), move them to another lowest-level category (categoryId), change how they are judged (lineType: 'fixed', 'variable', 'provision' or 'event'), whether they may be suggested for cutting (canBeCut), or make them part of a payslip (payslipId, from list_payslips or an earlier answer) with the kind they have on it (payslipKind: 'earning', 'companyContribution', 'deductionBeforeTax', 'tax' or 'deductionAfterTax'). Any line can be a percentage of a base instead of having typed amounts: percentage is { rate, baseLineId } to follow another line, or { rate, basePayslipId } to follow a payslip's gross pay (what its earnings lines are worth; list_payslips gives the ids), exactly one base, the rate from 0 to 100 with up to four decimals. The line is then worth the rate times what its base is worth each month from the current month, rounded to the cent, and follows it whenever the base changes, through a chain of lines in the same save; an override still wins in its month, and an event line as a base gives an amount only in the event's months. percentage: null clears it, and the line then keeps its current amounts as typed amounts, so nothing moves. A line can't follow itself or a line that follows it, directly or through others or a payslip's gross (refused, naming the chain); an event line, and a payslip's net pay line, can't follow anything. A line with a percentage takes no commits, yearly changes, seasonal variations or conditional changes: change or clear its percentage first. A line that other lines follow can't be removed until they are changed. A payslip line takes no payments, can't be tied to a rental unit, and can't leave its payslip or move to another one (remove it and add it again on the right payslip); a payslip's own net pay line is never one of its lines. What an item leaves out stays as it is. A line keeps its id and its amounts. A line's direction (income or expense), payers and beneficiary are not changed here.")]
    public static async Task<ListAnswer> ChangeLines(
        ToolList list,
        BudgetLineHandlers lines,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The changes: { lineId, name?, categoryId?, lineType?, canBeCut?, payslipId?, payslipKind?, percentage? }. Give at least one of name, categoryId, lineType, canBeCut, payslipId with payslipKind, or percentage ({ rate, baseLineId } or { rate, basePayslipId }, or null to clear).")] IReadOnlyList<ChangeLineItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            if (item.Name is null && item.CategoryId is null && item.LineType is null && item.CanBeCut is null && item.PayslipId is null && item.PayslipKind is null && item.Percentage is null)
            {
                return ItemAnswer.Refused(position, item.LineId, null, "Nothing to change: give a name, a categoryId, a lineType, canBeCut, a payslipId with its payslipKind, or a percentage.");
            }

            if (item.PayslipId is null != item.PayslipKind is null)
            {
                return ItemAnswer.Refused(position, item.LineId, item.Name, "Give payslipId and payslipKind together: a payslip line needs both its payslip and its kind.");
            }

            Result<LineDto, BudgetError> changed = await lines.EditLineAsync(
                year,
                item.LineId,
                new EditLineRequest(item.CategoryId, item.Name, item.LineType, CanBeCut: item.CanBeCut, PayslipId: item.PayslipId, PayslipKind: item.PayslipKind, Percentage: item.Percentage),
                cancellationToken,
                save: false);
            return changed.IsSuccess
                ? ItemAnswer.Ok(position, changed.Value.Id, changed.Value.Name)
                : ItemAnswer.Refused(position, item.LineId, item.Name, changed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_lines", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes budget lines for good, with their amounts. A line that other lines follow (their percentage has it as the base) can't be removed: change or clear their percentages first. A line with payments, or with an amount in a month that is already frozen, can't be removed: end it instead by committing \"0\" from the current month with commit_amounts.")]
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

    [McpServerTool(Name = "change_payers", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Changes who pays for a line from a month onwards (fromMonth 1 to 12, not before the current month), for any lines of the year in one call. payers is the whole split from that month: members (userId from list_members) with whole-number percents that add up to 100, replacing the payers the line had from that month; earlier months keep their payers. Only members who have signed in can pay. It changes no amount, only whose total the amount counts in. The line can be in the list again for a later month.")]
    public static async Task<ListAnswer> ChangePayers(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The splits: { lineId, fromMonth, payers: [{ userId, percent }] }.")] IReadOnlyList<ChangePayersItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<PayersChangeDto, BudgetError> changed = await plan.ChangePayersAsync(
                year,
                item.LineId,
                new PayersChangeRequest(item.FromMonth, item.Payers),
                cancellationToken,
                save: false);
            return changed.IsSuccess
                ? ItemAnswer.Ok(position, item.LineId)
                : ItemAnswer.Refused(position, item.LineId, null, changed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "commit_amounts", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Commits each line's monthly amount from a month onwards (fromMonth 1 to 12), for any lines of the year in one call. Amounts are decimal strings in rands with at most two decimal places, such as \"2200.00\"; \"0\" ends a line from that month. A month before the current month refuses every item, and so does an 'event' line (event lines have amounts in chosen months: set them with set_event_amounts) for that item alone, and a line with a percentage (its amount is calculated from its base; change or clear the percentage with change_lines). A line can be in the list once. When a line's amount differs between months, commit the first month's amounts and then commit the later month's amounts for just those lines (stacked commits): a line that is R2000 from January and R2200 from March is committed in January and again from March. Each accepted item answers the line's recalculated months. It never marks a category as set up: the member does that in Menlo.")]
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
                    $"{line.Name} is an 'event' line. Event lines have amounts in chosen months, and commit_amounts only sets the monthly amount of fixed, variable and provision lines. Remove it from items and set its amounts with set_event_amounts.");
            }

            if (line.Percentage is { } percentage)
            {
                return ItemAnswer.Refused(
                    position,
                    item.LineId,
                    line.Name,
                    $"{line.Name} is a percentage line: its amount is worked out from its base ({percentage.BaseName}). Remove it from items; change its percentage with change_lines, or clear it (percentage: null) to commit an amount.");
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
    [Description(Convention + "Use it for a line whose amount differs from its monthly amount in only some months, such as +25% in June to August or +R300 in December: it raises or lowers the line in those months only and leaves the other months as they are. Use commit_amounts instead for an amount that changes from a month onwards, and do not use this for an 'event' line (event lines have amounts in chosen months: use set_event_amounts). Each item is { lineId, months, percent | amount }: months are 1 to 12 with none twice; give exactly one of percent (a number such as 25 for +25%, not below -100) or amount (a decimal string in rands with at most two decimal places, negative for a fall, such as \"300.00\" or \"-150.00\"). Months before the current month are left alone: a variation naming them applies to its open months only, and an item whose months are all before the current month is refused. A different rate on the same months is added and stacks on the line; an item that has the same months and the same rate as a variation already on the line is skipped with created=false, so a repeated call adds nothing. Each accepted item answers the variation's id, created, and each month the line now has from the current month (months).")]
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

    [McpServerTool(Name = "add_triggers", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Adds triggers: things expected to happen in a month, such as a new job in September or a loan paid off in March. Changes that begin when a trigger happens are added with add_conditional_changes, which names the trigger by id. expectedMonth is 1 to 12 and can't be before the current month. A trigger whose name already exists (trimmed, ignoring case) in the same month is not added again: its id is returned with created=false. A trigger whose name exists in another month is refused, naming that trigger and its month; use change_triggers to move it. The answer's id is the trigger's id.")]
    public static async Task<ListAnswer> AddTriggers(
        ToolList list,
        BudgetTriggerHandlers triggers,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The triggers to add: { name, expectedMonth }.")] IReadOnlyList<AddTriggerItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            if (await triggers.FindByNameAsync(year, item.Name, cancellationToken) is { } existing)
            {
                return existing.ExpectedMonth == item.ExpectedMonth
                    ? ItemAnswer.Ok(position, existing.Id, existing.Name, created: false)
                    : ItemAnswer.Refused(position, existing.Id, existing.Name, new TriggerNameInOtherMonthError(existing.Name, existing.ExpectedMonth));
            }

            Result<TriggerDto, BudgetError> added = await triggers.AddAsync(year, new AddTriggerRequest(item.Name, item.ExpectedMonth), cancellationToken, save: false);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id, added.Value.Name, created: true)
                : ItemAnswer.Refused(position, null, item.Name, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "change_triggers", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Renames triggers (name), moves them to another month (expectedMonth, 1 to 12, not before the current month), or both; a trigger keeps its id. Moving a trigger recalculates every line whose changes follow it, from the current month, and months before the current month keep the amounts they had. Triggers are listed by list_triggers. A trigger can be in the list once.")]
    public static async Task<ListAnswer> ChangeTriggers(
        ToolList list,
        BudgetTriggerHandlers triggers,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The changes: { triggerId, name?, expectedMonth? }. Give at least one of name or expectedMonth.")] IReadOnlyList<ChangeTriggerItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default)
    {
        HashSet<Guid> seen = [];
        return await list.RunAsync(year, version, items, async (item, position) =>
        {
            if (!seen.Add(item.TriggerId))
            {
                return ItemAnswer.Refused(position, item.TriggerId, item.Name, "This trigger is in the list more than once. Change it once.");
            }

            if (item.Name is null && item.ExpectedMonth is null)
            {
                return ItemAnswer.Refused(position, item.TriggerId, null, "Nothing to change: give a name, an expectedMonth, or both.");
            }

            Result<TriggerDto, BudgetError> changed = await triggers.UpdateAsync(year, item.TriggerId, new UpdateTriggerRequest(item.Name, item.ExpectedMonth), cancellationToken, save: false);
            return changed.IsSuccess
                ? ItemAnswer.Ok(position, changed.Value.Id, changed.Value.Name)
                : ItemAnswer.Refused(position, item.TriggerId, item.Name, changed.Error);
        }, cancellationToken);
    }

    [McpServerTool(Name = "realize_triggers", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Marks triggers as having happened. It doesn't move the trigger's month and doesn't change any amount by itself. A trigger that has already happened stays as it is and is accepted. A trigger can't be put back by the agent: the household does that on the triggers page.")]
    public static async Task<ListAnswer> RealizeTriggers(
        ToolList list,
        BudgetTriggerHandlers triggers,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the triggers that happened, from list_triggers.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (triggerId, position) =>
        {
            Result<TriggerDto, BudgetError> realized = await triggers.RealizeAsync(year, triggerId, cancellationToken, save: false);
            return realized.IsSuccess
                ? ItemAnswer.Ok(position, realized.Value.Id, realized.Value.Name)
                : ItemAnswer.Refused(position, triggerId, null, realized.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_triggers", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes triggers for good. A trigger that still has effects (conditional changes, triggered who-pays changes or triggered rental shares), or that a proposal uses, can't be removed: remove those effects first (remove_conditional_changes, remove_triggered_payers and remove_triggered_rental_shares, in an earlier call).")]
    public static async Task<ListAnswer> RemoveTriggers(
        ToolList list,
        BudgetTriggerHandlers triggers,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the triggers to remove, from list_triggers.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (triggerId, position) =>
        {
            UnitResult<BudgetError> removed = await triggers.RemoveAsync(year, triggerId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, triggerId)
                : ItemAnswer.Refused(position, triggerId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "add_conditional_changes", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Use it for a change that begins when something happens, such as +10% from the month a new job starts or -R500 once a loan is paid off: the line rises or falls by the rate from the month of the trigger onwards, and moves when the trigger moves. Each item names its line and its trigger by id (triggerId, from list_triggers or add_triggers, from an earlier call). Give exactly one of percent (a number such as 10 for +10%, not below -100) or amount (a decimal string in rands with at most two decimal places, negative for a fall, such as \"500.00\" or \"-500.00\"). Do not use it for an 'event' line: it has no effect there and is refused; set an event line's amounts with set_event_amounts. Use add_seasonal_variations instead for a change in only some months that doesn't depend on something happening, and commit_amounts for an amount that changes from a month onwards. An item that has the same trigger and the same rate as a change already on the line is skipped with created=false, so a repeated call adds nothing; a different rate on the same trigger is added and stacks. Each accepted item answers the change's id, created, and each month the line now has from the current month (months).")]
    public static async Task<ListAnswer> AddConditionalChanges(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The changes to add: { lineId, triggerId, percent | amount }.")] IReadOnlyList<ConditionalChangeItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            decimal? amount = null;
            if (item.Amount is not null)
            {
                (amount, string? problem) = ReadAmount(item.Amount, signed: true);
                if (problem is not null)
                {
                    return ItemAnswer.Refused(position, item.LineId, null, problem);
                }
            }

            Result<ConditionalChangeBatchResult, BudgetError> added = await plan.AddConditionalChangeToBatchAsync(
                year,
                item.LineId,
                new ConditionalChangeRequest(item.TriggerId, item.Percent, amount),
                cancellationToken);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Change.Id, created: added.Value.Created, months: Months(added.Value.Change.Months))
                : ItemAnswer.Refused(position, item.LineId, null, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_conditional_changes", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes conditional changes (the changes that follow a trigger), by the ids get_budget lists in a line's conditionalChanges; never guess an id. The line is recalculated from the current month, and months before it keep the amounts they had. A correction is a removal followed by add_conditional_changes with the right rate. It never removes the trigger; use remove_triggers for that once nothing follows it. Each accepted item answers the change's id and each month its line now has from the current month (months).")]
    public static async Task<ListAnswer> RemoveConditionalChanges(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the conditional changes to remove, from get_budget.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (changeId, position) =>
        {
            if (await plan.FindLineOfAsync(year, AdjustmentKind.ConditionalChange, changeId, cancellationToken) is not { } lineId)
            {
                return ItemAnswer.Refused(position, changeId, null, "No conditional change with this id in this year's budget. Use ids from a line's conditionalChanges in get_budget for this year.");
            }

            UnitResult<BudgetError> removed = await plan.RemoveConditionalChangeAsync(year, lineId, changeId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, changeId, months: Months(await plan.PlannedFromNowAsync(year, lineId, cancellationToken)))
                : ItemAnswer.Refused(position, changeId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "add_triggered_payers", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Changes who pays for a line from the month a trigger happens in, and moves with the trigger. Each item names the line (lineId, from get_budget), the trigger (triggerId, from list_triggers or add_triggers) and payers: the whole split from that month, members (userId from list_members) with whole-number percents that add up to 100. Only members who have signed in can pay. Months before the current month keep who paid. When a dated change from change_payers starts in the same month, the triggered one wins; between two on the same trigger, the one added later wins. It changes no amount, only whose total the amount counts in. Each accepted item answers the effect's id; remove it with remove_triggered_payers.")]
    public static async Task<ListAnswer> AddTriggeredPayers(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The splits: { lineId, triggerId, payers: [{ userId, percent }] }.")] IReadOnlyList<TriggeredPayersItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<TriggeredPayersDto, BudgetError> added = await plan.AddTriggeredPayersAsync(
                year,
                item.LineId,
                new TriggeredPayersRequest(item.TriggerId, item.Payers),
                cancellationToken,
                save: false);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id)
                : ItemAnswer.Refused(position, item.LineId, null, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_triggered_payers", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes triggered who-pays changes, by the ids get_budget lists in a line's triggeredPayers; never guess an id. Months before the current month keep who paid. A correction is a removal followed by add_triggered_payers with the right split in a later call. It never removes the trigger; use remove_triggers for that once it has no effects.")]
    public static async Task<ListAnswer> RemoveTriggeredPayers(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the triggered who-pays changes to remove, from get_budget.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (effectId, position) =>
        {
            if (await plan.FindLineOfTriggerEffectAsync(year, rentalShare: false, effectId, cancellationToken) is not { } lineId)
            {
                return ItemAnswer.Refused(position, effectId, null, new TriggerEffectNotFoundError(effectId));
            }

            UnitResult<BudgetError> removed = await plan.RemoveTriggeredPayersAsync(year, lineId, effectId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, effectId)
                : ItemAnswer.Refused(position, effectId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "add_triggered_rental_shares", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Gives a rental unit (rentalUnitId, from list_rental_units) a share of an expense line from the month a trigger happens in, and moves with the trigger. Each item names the line (lineId, from get_budget), the trigger (triggerId, from list_triggers or add_triggers) and percent, 0 to 100. The units that share a line can't have more than 100 percent of it between them in any month, triggered shares included. Months before the current month keep each unit's share. When a dated share from set_rental_shares starts in the same month, the triggered one wins. Only an expense line can have shares. A share changes no amount of the line. Each accepted item answers the effect's id; remove it with remove_triggered_rental_shares.")]
    public static async Task<ListAnswer> AddTriggeredRentalShares(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The shares: { lineId, triggerId, rentalUnitId, percent }.")] IReadOnlyList<TriggeredRentalShareItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            Result<TriggeredRentalShareDto, BudgetError> added = await plan.AddTriggeredRentalShareAsync(
                year,
                item.LineId,
                new TriggeredRentalShareRequest(item.TriggerId, item.RentalUnitId, item.Percent),
                cancellationToken,
                save: false);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id)
                : ItemAnswer.Refused(position, item.LineId, null, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_triggered_rental_shares", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes triggered rental shares, by the ids get_budget lists in a line's triggeredRentalShares; never guess an id. Months before the current month keep each unit's share. A correction is a removal followed by add_triggered_rental_shares with the right percent in a later call. It never removes the trigger; use remove_triggers for that once it has no effects.")]
    public static async Task<ListAnswer> RemoveTriggeredRentalShares(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the triggered rental shares to remove, from get_budget.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (effectId, position) =>
        {
            if (await plan.FindLineOfTriggerEffectAsync(year, rentalShare: true, effectId, cancellationToken) is not { } lineId)
            {
                return ItemAnswer.Refused(position, effectId, null, new TriggerEffectNotFoundError(effectId));
            }

            UnitResult<BudgetError> removed = await plan.RemoveTriggeredRentalShareAsync(year, lineId, effectId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, effectId)
                : ItemAnswer.Refused(position, effectId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "set_event_amounts", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Gives an 'event' line an amount in a month: the way to give amounts to a line that only has amounts in some months, such as a service every September. Only an event line takes amounts this way; commit_amounts is for fixed, variable and provision lines. month is 1 to 12 and can't be before the current month. Amounts are decimal strings in rands with at most two decimal places and not below zero, such as \"2400.00\". Setting a month that already has an amount replaces it. A line and month can be in the list again, and the last item wins. Each accepted item answers the line's id and each month it now has from the current month (months). Remove an amount with remove_event_amounts.")]
    public static async Task<ListAnswer> SetEventAmounts(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The amounts: { lineId, month, amount }.")] IReadOnlyList<MonthAmountItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            (decimal? amount, string? problem) = ReadAmount(item.Amount, signed: false);
            if (problem is not null)
            {
                return ItemAnswer.Refused(position, item.LineId, null, problem);
            }

            Result<EventAmountDto, BudgetError> set = await plan.SetEventAmountAsync(year, item.LineId, item.Month, new EventAmountRequest(amount!.Value), cancellationToken, save: false);
            return set.IsSuccess
                ? ItemAnswer.Ok(position, item.LineId, months: Months(await plan.PlannedFromNowAsync(year, item.LineId, cancellationToken)))
                : ItemAnswer.Refused(position, item.LineId, null, set.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_event_amounts", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes an 'event' line's amount in a month, so the month is R0 again. month is 1 to 12 and can't be before the current month; a month with no amount is refused. Each accepted item answers the line's id and each month it now has from the current month (months).")]
    public static async Task<ListAnswer> RemoveEventAmounts(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The amounts to remove: { lineId, month }.")] IReadOnlyList<LineMonthItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            UnitResult<BudgetError> removed = await plan.RemoveEventAmountAsync(year, item.LineId, item.Month, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, item.LineId, months: Months(await plan.PlannedFromNowAsync(year, item.LineId, cancellationToken)))
                : ItemAnswer.Refused(position, item.LineId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "add_yearly_changes", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description(Convention + "Use it for a change a line gets every year from a month onwards, such as +7% to the water bill from July. fromMonth is 1 to 12 and can't be before the current month. Give exactly one of percent (a number such as 10 for +10%, not below -100) or amount (a decimal string in rands with at most two decimal places, negative for a fall). Use commit_amounts for an amount that simply changes from a month, add_seasonal_variations for months only, and add_conditional_changes for a change that waits for something to happen. A different rate or month is added and stacks on the line. A line that follows inflation stops following it, since its yearly changes then carry into next year instead. Each accepted item answers the change's id and each month the line now has from the current month (months).")]
    public static async Task<ListAnswer> AddYearlyChanges(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The changes to add: { lineId, fromMonth, percent | amount }.")] IReadOnlyList<YearlyChangeItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            decimal? amount = null;
            if (item.Amount is not null)
            {
                (amount, string? problem) = ReadAmount(item.Amount, signed: true);
                if (problem is not null)
                {
                    return ItemAnswer.Refused(position, item.LineId, null, problem);
                }
            }

            Result<YearlyChangeDto, BudgetError> added = await plan.AddYearlyChangeAsync(
                year,
                item.LineId,
                new YearlyChangeRequest(item.FromMonth, item.Percent, amount),
                cancellationToken,
                save: false);
            return added.IsSuccess
                ? ItemAnswer.Ok(position, added.Value.Id, months: Months(await plan.PlannedFromNowAsync(year, item.LineId, cancellationToken)))
                : ItemAnswer.Refused(position, item.LineId, null, added.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_yearly_changes", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes yearly changes, by the ids get_budget lists in a line's yearlyChanges; never guess an id. The line is recalculated from the current month, and months before it keep the amounts they had. A correction is a removal followed by add_yearly_changes. Each accepted item answers the change's id and each month its line now has from the current month (months).")]
    public static async Task<ListAnswer> RemoveYearlyChanges(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the yearly changes to remove, from get_budget.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (changeId, position) =>
        {
            if (await plan.FindLineOfAsync(year, AdjustmentKind.YearlyChange, changeId, cancellationToken) is not { } lineId)
            {
                return ItemAnswer.Refused(position, changeId, null, "No yearly change with this id in this year's budget. Use ids from a line's yearlyChanges in get_budget for this year.");
            }

            UnitResult<BudgetError> removed = await plan.RemoveYearlyChangeAsync(year, lineId, changeId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, changeId, months: Months(await plan.PlannedFromNowAsync(year, lineId, cancellationToken)))
                : ItemAnswer.Refused(position, changeId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_seasonal_variations", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes seasonal variations, by the ids get_budget lists in a line's seasonalVariations; never guess an id. The line is recalculated from the current month, and months before it keep the amounts they had. A correction is a removal followed by add_seasonal_variations with the right rate. Each accepted item answers the variation's id and each month its line now has from the current month (months).")]
    public static async Task<ListAnswer> RemoveSeasonalVariations(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The ids of the seasonal variations to remove, from get_budget.")] IReadOnlyList<Guid> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (variationId, position) =>
        {
            if (await plan.FindLineOfAsync(year, AdjustmentKind.SeasonalVariation, variationId, cancellationToken) is not { } lineId)
            {
                return ItemAnswer.Refused(position, variationId, null, "No seasonal variation with this id in this year's budget. Use ids from a line's seasonalVariations in get_budget for this year.");
            }

            UnitResult<BudgetError> removed = await plan.RemoveSeasonalVariationAsync(year, lineId, variationId, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, variationId, months: Months(await plan.PlannedFromNowAsync(year, lineId, cancellationToken)))
                : ItemAnswer.Refused(position, variationId, null, removed.Error);
        }, cancellationToken);

    [McpServerTool(Name = "set_overrides", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description(Convention + "Overrides one month of a line with an amount, whatever its other amounts and changes would make that month: use it to fix a single month. month is 1 to 12 and can't be before the current month. Amounts are decimal strings in rands with at most two decimal places and not below zero, such as \"1800.00\". Overriding a month that is already overridden replaces the override. Each accepted item answers the line's id and each month it now has from the current month (months). Remove an override with remove_overrides.")]
    public static async Task<ListAnswer> SetOverrides(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The overrides: { lineId, month, amount }.")] IReadOnlyList<MonthAmountItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            (decimal? amount, string? problem) = ReadAmount(item.Amount, signed: false);
            if (problem is not null)
            {
                return ItemAnswer.Refused(position, item.LineId, null, problem);
            }

            Result<OverrideDto, BudgetError> set = await plan.OverrideAsync(year, item.LineId, item.Month, new OverrideRequest(amount!.Value), cancellationToken, save: false);
            return set.IsSuccess
                ? ItemAnswer.Ok(position, item.LineId, months: Months(await plan.PlannedFromNowAsync(year, item.LineId, cancellationToken)))
                : ItemAnswer.Refused(position, item.LineId, null, set.Error);
        }, cancellationToken);

    [McpServerTool(Name = "remove_overrides", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description(Convention + "Removes the override on a month of a line, so the month has its calculated amount again. month is 1 to 12 and can't be before the current month; a month with no override is refused. Each accepted item answers the line's id and each month it now has from the current month (months).")]
    public static async Task<ListAnswer> RemoveOverrides(
        ToolList list,
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The overrides to remove: { lineId, month }.")] IReadOnlyList<LineMonthItem> items,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default) =>
        await list.RunAsync(year, version, items, async (item, position) =>
        {
            UnitResult<BudgetError> removed = await plan.RemoveOverrideAsync(year, item.LineId, item.Month, cancellationToken, save: false);
            return removed.IsSuccess
                ? ItemAnswer.Ok(position, item.LineId, months: Months(await plan.PlannedFromNowAsync(year, item.LineId, cancellationToken)))
                : ItemAnswer.Refused(position, item.LineId, null, removed.Error);
        }, cancellationToken);

    private static IReadOnlyList<PlannedMonthItem> Months(IReadOnlyList<PlannedMonthDto> months) =>
        [.. months.Select(m => new PlannedMonthItem(m.Month, m.Amount))];

    // Reads an amount a tool was given as text, or says why it can't be: not a number, too many decimals, or too large
    private static (decimal? Amount, string? Problem) ReadAmount(string? text, bool signed)
    {
        try
        {
            decimal amount = signed ? AmountParser.ParseSigned(text) : AmountParser.Parse(text);
            return Money.IsStorable(amount) ? (amount, null) : (null, $"'{text}' is too large an amount.");
        }
        catch (McpException exception)
        {
            return (null, exception.Message);
        }
    }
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
    [property: Description("The lowest-level category for its net pay line. Leave out to put it with the other payslips' net pay, or in the root category 'Payslips' for the budget's first payslip.")] Guid? CategoryId = null);

/// <summary>One rename of a <c>rename_payslips</c> list: <c>{ payslipId, name }</c>.</summary>
public sealed record RenamePayslipItem(
    [property: Description("The payslip to rename, from list_payslips.")] Guid PayslipId,
    [property: Description("The payslip's new name.")] string? Name);

/// <summary>One line of an <c>add_lines</c> list.</summary>
public sealed record AddLineItem(
    [property: Description("The id of the lowest-level category, from list_categories.")] Guid CategoryId,
    [property: Description("The line's name.")] string? Name,
    [property: Description("'income' or 'expense'.")] LineDirection? Direction,
    [property: Description("'fixed', 'variable', 'provision' or 'event'. An 'event' line has amounts in chosen months, set with set_event_amounts.")] LineType? LineType,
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

/// <summary>One change of a <c>change_lines</c> list: <c>{ lineId, name?, categoryId?, lineType?, canBeCut?, payslipId?, payslipKind?, percentage? }</c>.</summary>
public sealed record ChangeLineItem(
    [property: Description("The line to change, from get_budget.")] Guid LineId,
    [property: Description("The line's new name. Leave out to keep it.")] string? Name = null,
    [property: Description("The lowest-level category to move the line to. Leave out to keep it where it is.")] Guid? CategoryId = null,
    [property: Description("'fixed', 'variable', 'provision' or 'event'. Leave out to keep it.")] LineType? LineType = null,
    [property: Description("Whether the line may be suggested for cutting. Leave out to keep it.")] bool? CanBeCut = null,
    [property: Description("The payslip to make the line part of, from list_payslips. Give it with payslipKind. Leave out to keep it.")] Guid? PayslipId = null,
    [property: Description("What the line is on its payslip: 'earning', 'companyContribution', 'deductionBeforeTax', 'tax' or 'deductionAfterTax'. Give it with payslipId.")] PayslipKind? PayslipKind = null,
    [property: Description("What the line is worth as a percentage of its base: { rate, baseLineId } to follow a line, or { rate, basePayslipId } to follow a payslip's gross; the rate is 0 to 100 with up to four decimals, such as 18.5. null clears it. Leave out to keep it.")] PercentageValue? Percentage = null);

/// <summary>One split of a <c>change_payers</c> list: <c>{ lineId, fromMonth, payers }</c>.</summary>
public sealed record ChangePayersItem(
    [property: Description("The line, from get_budget.")] Guid LineId,
    [property: Description("The month, 1 to 12, the split starts in. Not before the current month.")] int FromMonth,
    [property: Description("Who pays from that month, with whole-number percents adding to 100.")] IReadOnlyList<PayerDto>? Payers);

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


/// <summary>One trigger of an <c>add_triggers</c> list: <c>{ name, expectedMonth }</c>.</summary>
public sealed record AddTriggerItem(
    [property: Description("What is expected to happen, such as 'New job'.")] string? Name,
    [property: Description("The month, 1 to 12, it is expected in. Not before the current month.")] int ExpectedMonth);

/// <summary>One change of a <c>change_triggers</c> list: <c>{ triggerId, name?, expectedMonth? }</c>.</summary>
public sealed record ChangeTriggerItem(
    [property: Description("The trigger to change, from list_triggers.")] Guid TriggerId,
    [property: Description("The new name. Leave out to keep it.")] string? Name = null,
    [property: Description("The new month, 1 to 12. Leave out to keep it.")] int? ExpectedMonth = null);

/// <summary>One change of an <c>add_conditional_changes</c> list: <c>{ lineId, triggerId, percent | amount }</c>.</summary>
public sealed record ConditionalChangeItem(
    [property: Description("The line, from get_budget.")] Guid LineId,
    [property: Description("The trigger the change follows, from list_triggers or add_triggers.")] Guid TriggerId,
    [property: Description("A percentage such as 10 for +10%, not below -100. Give this or amount.")] decimal? Percent = null,
    [property: Description("An amount in rands as a decimal string, negative for a fall. Give this or percent.")] string? Amount = null);

/// <summary>One split of an <c>add_triggered_payers</c> list: <c>{ lineId, triggerId, payers }</c>.</summary>
public sealed record TriggeredPayersItem(
    [property: Description("The line, from get_budget.")] Guid LineId,
    [property: Description("The trigger the split follows, from list_triggers or add_triggers.")] Guid TriggerId,
    [property: Description("Who pays from the trigger's month, with whole-number percents adding to 100.")] IReadOnlyList<PayerDto>? Payers);

/// <summary>One share of an <c>add_triggered_rental_shares</c> list: <c>{ lineId, triggerId, rentalUnitId, percent }</c>.</summary>
public sealed record TriggeredRentalShareItem(
    [property: Description("The expense line, from get_budget.")] Guid LineId,
    [property: Description("The trigger the share follows, from list_triggers or add_triggers.")] Guid TriggerId,
    [property: Description("The rental unit, from list_rental_units.")] Guid RentalUnitId,
    [property: Description("The unit's share of the line from the trigger's month, 0 to 100.")] decimal Percent);

/// <summary>One amount of a <c>set_event_amounts</c> or <c>set_overrides</c> list: <c>{ lineId, month, amount }</c>.</summary>
public sealed record MonthAmountItem(
    [property: Description("The line, from get_budget.")] Guid LineId,
    [property: Description("The month, 1 to 12. Not before the current month.")] int Month,
    [property: Description("The amount in rands as a decimal string, such as \"2400.00\". Not below zero.")] string? Amount);

/// <summary>One month of a line, as a <c>remove_event_amounts</c> or <c>remove_overrides</c> list names it.</summary>
public sealed record LineMonthItem(
    [property: Description("The line, from get_budget.")] Guid LineId,
    [property: Description("The month, 1 to 12. Not before the current month.")] int Month);

/// <summary>One change of an <c>add_yearly_changes</c> list: <c>{ lineId, fromMonth, percent | amount }</c>.</summary>
public sealed record YearlyChangeItem(
    [property: Description("The line, from get_budget.")] Guid LineId,
    [property: Description("The month, 1 to 12, the change starts in. Not before the current month.")] int FromMonth,
    [property: Description("A percentage such as 10 for +10%, not below -100. Give this or amount.")] decimal? Percent = null,
    [property: Description("An amount in rands as a decimal string, negative for a fall. Give this or percent.")] string? Amount = null);

using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.ValueObjects;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Mcp;

/// <summary>The budget tools Claude can call, as the member who signed in.</summary>
[McpServerToolType]
public sealed class BudgetTools
{
    [McpServerTool(Name = "create_budget", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description("Creates the budget for one calendar year, empty: no categories, lines or payslips. Answers its id, year and version (an opaque string; pass it to the write tools and to delete_budget, no get_budget needed). A year that already has a budget is refused with Budget.YearTaken and nothing changes.")]
    public static async Task<CreatedBudgetItem> CreateBudget(
        BudgetHandlers budgets,
        IBudgetContext context,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken)
    {
        Result<BudgetDto, BudgetError> created = await budgets.CreateAsync(year, cancellationToken);
        if (created.IsFailure)
        {
            throw new McpException($"{created.Error.Code}: {created.Error.Message}");
        }

        BudgetAggregate budget = await context.LoadBudgetAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);
        return new CreatedBudgetItem(created.Value.Id, created.Value.Year, context.VersionOf(budget));
    }

    [McpServerTool(Name = "delete_budget", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description("Deletes one year's whole budget for good: its categories, lines and their amounts, payslips, triggers and proposals. Beneficiary tags and rental units belong to the household and stay. Use it to import a year again, then call create_budget. Pass the version from get_budget or create_budget; a missing or stale version is refused and nothing is deleted. Refused with Budget.HasPayments when any line has a payment, and with Budget.YearStarted when the year has started, because its months are then frozen.")]
    public static async Task<DeletedBudgetItem> DeleteBudget(
        BudgetHandlers budgets,
        IBudgetContext context,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("Required: the budget's version from get_budget, or from create_budget or the last write answer. If it is missing, or the budget has changed since, the call is refused and nothing is deleted.")] string? version = null,
        CancellationToken cancellationToken = default)
    {
        BudgetAggregate budget = await context.LoadBudgetAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);
        if (string.IsNullOrWhiteSpace(version) || !string.Equals(context.VersionOf(budget), version.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw BudgetImport.StaleVersionRefused();
        }

        try
        {
            UnitResult<BudgetError> deleted = await budgets.DeleteAsync(year, cancellationToken);
            if (deleted.IsFailure)
            {
                throw new McpException($"{deleted.Error.Code}: {deleted.Error.Message}");
            }
        }
        catch (Exception exception) when (BudgetConflicts.IsConflict(exception))
        {
            throw BudgetImport.StaleVersionRefused();
        }

        return new DeletedBudgetItem(year, Deleted: true);
    }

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

    [McpServerTool(Name = "list_triggers", ReadOnly = true)]
    [Description("Lists a year's triggers: each has an id, name, expectedMonth (1 to 12) and state (expected or happened), earliest month first. A trigger is something expected to happen, such as a new job; conditional changes follow it. Call it before adding conditional changes, or changing, realizing or removing triggers, to get ids. Fails if the year has no budget: the budget must be created in Menlo first.")]
    public static async Task<IReadOnlyList<TriggerDto>> ListTriggers(
        BudgetTriggerHandlers triggers,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        await triggers.ListAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);

    [McpServerTool(Name = "get_budget", ReadOnly = true)]
    [Description("Reads a year's whole budget: every category (with isSetUp, whether the member has saved its form) and its lines, each with its amount for the twelve months (months, January first), its total, its seasonal variations and its triggered changes (with ids, rates, months and the trigger's id), then the budget's triggers (id, name, expectedMonth, state; earliest month first) and its version, an opaque string that changes whenever the budget is changed. Call it before changing the budget, and after an import to compare totals with the workbook. Fails if the year has no budget.")]
    public static async Task<BudgetReadDto> GetBudget(
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        await plan.GetBudgetAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);
}

/// <summary>A budget as <c>create_budget</c> answers it.</summary>
public sealed record CreatedBudgetItem(Guid Id, int Year, string Version);

/// <summary>What <c>delete_budget</c> answers: the year, and that its budget is gone.</summary>
public sealed record DeletedBudgetItem(int Year, bool Deleted);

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

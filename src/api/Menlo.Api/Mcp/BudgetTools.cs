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

using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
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
    [Description("Lists a year's payslips: each has an id, name, owner (ownerId, a userId from list_members), its net pay line (netPay: the income line whose amounts Menlo works out from the payslip's lines, with its amount for each month) and its lines (lines: id, name, direction and the kind each has on the payslip: earning, companyContribution, deductionBeforeTax, tax or deductionAfterTax; a tax line with a rate also has taxRate, the percentage of the payslip's gross, earnings only, the line is worth each month; the net pay line is not among them). Call it before renaming or removing payslips or joining lines to one with change_lines. Fails if the year has no budget: the budget must be created in Menlo first.")]
    public static async Task<IReadOnlyList<PayslipItem>> ListPayslips(
        PayslipHandlers payslips,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        [.. (await payslips.ListAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year)).Select(p => new PayslipItem(
            p.Payslip.Id,
            p.Payslip.Name,
            p.Payslip.OwnerId,
            new PayslipNetPayItem(p.Payslip.NetPay.Id, p.Payslip.NetPay.Name, [.. p.Payslip.NetPayPlan.Select(m => new PlannedMonthItem(m.Month, m.Amount))]),
            [.. p.Lines.Select(l => new PayslipLineItem(l.Id, l.Name, l.Direction, l.PayslipKind, l.TaxRate))]))];

    [McpServerTool(Name = "list_triggers", ReadOnly = true)]
    [Description("Lists a year's triggers: each has an id, name, expectedMonth (1 to 12) and state (expected or happened), earliest month first. A trigger is something expected to happen, such as a new job; conditional changes, triggered who-pays changes and triggered rental shares follow it. Call it before adding those effects, or changing, realizing or removing triggers, to get ids. Fails if the year has no budget: the budget must be created in Menlo first.")]
    public static async Task<IReadOnlyList<TriggerDto>> ListTriggers(
        BudgetTriggerHandlers triggers,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        await triggers.ListAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);

    [McpServerTool(Name = "get_budget", ReadOnly = true)]
    [Description("Reads a year's budget: every category (with isSetUp, whether the member has saved its form) and its lines, each with its amount for the twelve months (months, January first), its total, its seasonal variations, its triggered changes (with ids, rates, months and the trigger's id), its triggeredPayers (who pays from a trigger's month: id, triggerId, payers) and its triggeredRentalShares (id, triggerId, rentalUnitId, percent), then the budget's triggers (id, name, expectedMonth, state; earliest month first) and its version, an opaque string that changes whenever the budget is changed. Pass categoryIds and/or lineIds to read only part of it: a category id brings its subcategories too, lineIds bring only those lines (in their categories), and when both are given a line must match both. With neither, everything comes back. An id that isn't in the year's budget is refused with the reason and nothing is read. The triggers and version always come back whole. Call it before changing the budget, and after an import to compare lines with the workbook. Fails if the year has no budget.")]
    public static async Task<BudgetReadDto> GetBudget(
        BudgetPlanHandlers plan,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("Optional: only these categories' lines. A category includes its subcategories. Ids from list_categories.")] IReadOnlyList<Guid>? categoryIds = null,
        [Description("Optional: only these lines. Ids from get_budget.")] IReadOnlyList<Guid>? lineIds = null,
        CancellationToken cancellationToken = default)
    {
        BudgetReadDto budget = await plan.GetBudgetAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);
        return BudgetReadFilter.Apply(budget, categoryIds, lineIds);
    }

    [McpServerTool(Name = "get_totals", ReadOnly = true)]
    [Description("Reads a year's budgeted totals for each month, 1 to 12, as the budget page's views work them out; amounts are rand strings with two decimals. A member's totals (memberId, from list_members) are income (their payslips' net pay among it), expenses and net. The household's (household: true) are income, expenses and net of all members together. A rental unit's (rentalUnitId, from list_rental_units) are its income, expenses and rental profit. Give at most one of memberId, household and rentalUnitId; with none, the answer holds the household, every member who has signed in and every rental unit. Budgeted figures only, no payments. An unknown member or rental unit is refused with the reason. Fails if the year has no budget.")]
    public static async Task<TotalsAnswer> GetTotals(
        BudgetViewHandlers views,
        RentalViewHandlers rentals,
        RentalUnitHandlers rentalUnits,
        MemberHandlers members,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("Optional: only this member's totals. A userId from list_members.")] Guid? memberId = null,
        [Description("Optional: true for only the household's totals.")] bool? household = null,
        [Description("Optional: only this rental unit's totals. An id from list_rental_units.")] Guid? rentalUnitId = null,
        CancellationToken cancellationToken = default)
    {
        bool householdOnly = household == true;
        if ((memberId is not null ? 1 : 0) + (householdOnly ? 1 : 0) + (rentalUnitId is not null ? 1 : 0) > 1)
        {
            throw new McpException("Give at most one of memberId, household and rentalUnitId, or none for all of them.");
        }

        bool all = memberId is null && !householdOnly && rentalUnitId is null;
        IReadOnlyList<MemberDto> signedIn = memberId is not null || all ? await members.ListAsync(cancellationToken) : [];
        IReadOnlyList<TotalsMonthItem>? householdMonths = null;
        List<MemberTotalsItem> memberTotals = [];
        List<RentalUnitTotalsItem> unitTotals = [];

        if (householdOnly || all)
        {
            BudgetViewDto view = Read(await views.GetHouseholdAsync(year, cancellationToken), year);
            householdMonths = Months(view);
        }

        if (memberId is not null)
        {
            BudgetViewDto view = Read(await views.GetMemberAsync(year, memberId.Value, cancellationToken), year);
            memberTotals.Add(new MemberTotalsItem(memberId.Value, signedIn.FirstOrDefault(m => m.Id == memberId.Value)?.DisplayName ?? "Member", Months(view)));
        }
        else if (all)
        {
            foreach (MemberDto member in signedIn)
            {
                BudgetViewDto view = Read(await views.GetMemberAsync(year, member.Id, cancellationToken), year);
                memberTotals.Add(new MemberTotalsItem(member.Id, member.DisplayName, Months(view)));
            }
        }

        if (rentalUnitId is not null || all)
        {
            IReadOnlyList<RentalUnitDto> units = all ? await rentalUnits.ListAsync(cancellationToken) : [new RentalUnitDto(rentalUnitId!.Value, string.Empty)];
            foreach (RentalUnitDto unit in units)
            {
                RentalViewDto view = Read(await rentals.GetAsync(year, unit.Id, cancellationToken), year);
                unitTotals.Add(new RentalUnitTotalsItem(
                    view.RentalUnitId,
                    view.Name,
                    [.. view.Months.Select(m => new RentalTotalsMonthItem(m.Month, Rand(m.IncomePlanned), Rand(m.ExpensesPlanned), Rand(m.ProfitPlanned)))]));
            }
        }

        return new TotalsAnswer(year, householdMonths, memberTotals, unitTotals);
    }

    private static T Read<T>(Result<T, BudgetError> read, int year)
    {
        if (read.IsSuccess)
        {
            return read.Value;
        }

        throw read.Error is BudgetNotFoundError
            ? BudgetImport.NoBudget(year)
            : new McpException($"{read.Error.Code}: {read.Error.Message}");
    }

    private static IReadOnlyList<TotalsMonthItem> Months(BudgetViewDto view) =>
        [.. Enumerable.Range(0, 12).Select(i => new TotalsMonthItem(
            i + 1,
            Rand(view.Totals.IncomePlanned[i]),
            Rand(view.Totals.ExpensesPlanned[i]),
            Rand(view.Totals.NetPlanned[i])))];

    private static string Rand(decimal amount) => amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>What <c>get_totals</c> answers: the household's totals, each member's and each rental unit's, as asked.</summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Household">The household's twelve months, or <see langword="null"/> when a member or rental unit was asked for.</param>
/// <param name="Members">The members' totals; empty when the household or a rental unit was asked for.</param>
/// <param name="RentalUnits">The rental units' totals; empty when the household or a member was asked for.</param>
public sealed record TotalsAnswer(
    int Year,
    IReadOnlyList<TotalsMonthItem>? Household,
    IReadOnlyList<MemberTotalsItem> Members,
    IReadOnlyList<RentalUnitTotalsItem> RentalUnits);

/// <summary>A month's budgeted income, expenses and net, in rand with two decimals.</summary>
public sealed record TotalsMonthItem(int Month, string Income, string Expenses, string Net);

/// <summary>A member's twelve months.</summary>
public sealed record MemberTotalsItem(Guid MemberId, string Name, IReadOnlyList<TotalsMonthItem> Months);

/// <summary>A rental unit's month: its income, expenses and rental profit, in rand with two decimals.</summary>
public sealed record RentalTotalsMonthItem(int Month, string Income, string Expenses, string Profit);

/// <summary>A rental unit's twelve months.</summary>
public sealed record RentalUnitTotalsItem(Guid RentalUnitId, string Name, IReadOnlyList<RentalTotalsMonthItem> Months);

/// <summary>Narrows what <c>get_budget</c> reads to some categories or lines.</summary>
public static class BudgetReadFilter
{
    /// <summary>
    /// Keeps the categories asked for (with their subcategories) and the lines asked for.
    /// </summary>
    /// <param name="budget">The whole budget.</param>
    /// <param name="categoryIds">The categories to keep, or none for all.</param>
    /// <param name="lineIds">The lines to keep, or none for all.</param>
    /// <returns>The budget with only those categories and lines; triggers and version are kept whole.</returns>
    /// <exception cref="McpException">An id is not in the budget.</exception>
    public static BudgetReadDto Apply(BudgetReadDto budget, IReadOnlyList<Guid>? categoryIds, IReadOnlyList<Guid>? lineIds)
    {
        bool byCategory = categoryIds is { Count: > 0 };
        bool byLine = lineIds is { Count: > 0 };
        if (!byCategory && !byLine)
        {
            return budget;
        }

        if (byCategory)
        {
            HashSet<Guid> known = [.. budget.Categories.Select(c => c.Id)];
            Guid[] unknown = [.. categoryIds!.Where(id => !known.Contains(id)).Distinct()];
            if (unknown.Length > 0)
            {
                throw new McpException($"{new CategoryNotFoundError(new CategoryId(unknown[0])).Code}: No such category in this year's budget: {string.Join(", ", unknown)}. Use ids from list_categories for this year.");
            }
        }

        if (byLine)
        {
            HashSet<Guid> known = [.. budget.Categories.SelectMany(c => c.Lines).Select(l => l.Id)];
            Guid[] unknown = [.. lineIds!.Where(id => !known.Contains(id)).Distinct()];
            if (unknown.Length > 0)
            {
                throw new McpException($"{new LineNotFoundError(new LineId(unknown[0])).Code}: No such line in this year's budget: {string.Join(", ", unknown)}. Use ids from get_budget for this year.");
            }
        }

        HashSet<Guid> categories = byCategory ? [.. categoryIds!] : [];
        HashSet<Guid> lines = byLine ? [.. lineIds!] : [];
        List<PlanCategoryDto> kept = [];
        foreach (PlanCategoryDto category in budget.Categories)
        {
            if (byCategory && !categories.Contains(category.Id) && !(category.ParentId is { } parent && categories.Contains(parent)))
            {
                continue;
            }

            if (!byLine)
            {
                kept.Add(category);
                continue;
            }

            PlanLineDto[] matching = [.. category.Lines.Where(l => lines.Contains(l.Id))];
            if (matching.Length > 0)
            {
                kept.Add(category with { Lines = matching });
            }
        }

        return budget with { Categories = kept };
    }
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
public sealed record PayslipLineItem(Guid LineId, string Name, LineDirection Direction, PayslipKind? Kind, decimal? TaxRate = null);

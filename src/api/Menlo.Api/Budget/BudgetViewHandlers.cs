using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be read of a budget's views: each member's personal view and the household's, which is their sum. The JSON
/// endpoints call these, and so will the budget page.
/// </summary>
public sealed class BudgetViewHandlers(IBudgetContext context, IUserContext users)
{
    /// <summary>
    /// Reads the household view of a year: the sum of every member's personal view.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The view, or why it can't be read: the year has no budget.</returns>
    public async Task<Result<BudgetViewDto, BudgetError>> GetHouseholdAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        MemberActuals actuals = await context.ReadMemberActualsAsync(budget.Id, cancellationToken);
        List<UserId> members = await MembersOfAsync(budget, actuals, cancellationToken);
        List<BudgetView> views = [.. members.Select(member => BudgetView.Personal(budget, member, actuals))];
        Dictionary<UserId, string> names = await users.Users.AsNoTracking().ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);

        return ToDto(
            year,
            BudgetView.Household(views),
            [.. views.Select(view => new MemberNetDto(
                view.MemberId!.Value.Value,
                names.GetValueOrDefault(view.MemberId.Value) ?? "Member",
                view.Totals.NetPlanned,
                view.Totals.NetActual))]);
    }

    /// <summary>
    /// Reads one member's personal view of a year.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="userId">The member's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The view, or why it can't be read: the year has no budget, or the member hasn't signed in.</returns>
    public async Task<Result<BudgetViewDto, BudgetError>> GetMemberAsync(int year, Guid userId, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UserId member = new(userId);
        if (!await users.Users.AsNoTracking().AnyAsync(user => user.Id == member, cancellationToken))
        {
            return new MemberNotFoundError(member);
        }

        MemberActuals actuals = await context.ReadMemberActualsAsync(budget.Id, cancellationToken);

        return ToDto(year, BudgetView.Personal(budget, member, actuals), null);
    }

    /// <summary>
    /// Reads the members of a budget by name: the members who have signed in, and anyone the budget names who hasn't.
    /// </summary>
    /// <param name="budget">The budget.</param>
    /// <param name="actuals">What the budget's payments add up to, by member.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Each member's name, or Member for one who hasn't signed in.</returns>
    public async Task<IReadOnlyDictionary<UserId, string>> ReadMemberNamesAsync(
        BudgetAggregate budget, MemberActuals actuals, CancellationToken cancellationToken)
    {
        List<UserId> members = await MembersOfAsync(budget, actuals, cancellationToken);
        Dictionary<UserId, string> names = await users.Users.AsNoTracking().ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);

        return members.ToDictionary(member => member, member => names.GetValueOrDefault(member) ?? "Member");
    }

    // The members who have signed in, plus anyone the budget names who hasn't: a payer, an owner or a payment's member
    private async Task<List<UserId>> MembersOfAsync(BudgetAggregate budget, MemberActuals actuals, CancellationToken cancellationToken)
    {
        HashSet<UserId> members = [.. await users.Users.AsNoTracking().Select(user => user.Id).ToListAsync(cancellationToken)];
        members.UnionWith(actuals.Members);
        members.UnionWith(budget.Payslips.Select(payslip => payslip.OwnerId));
        foreach (Line line in budget.Lines)
        {
            members.UnionWith(line.Payers.Select(payer => payer.UserId));
            members.UnionWith(line.PayerChanges.Select(change => change.UserId));
        }

        return [.. members.OrderBy(member => member.Value)];
    }

    private static BudgetViewDto ToDto(int year, BudgetView view, IReadOnlyList<MemberNetDto>? members) => new(
        year,
        view.MemberId?.Value,
        [.. view.Payslips.Select(payslip => new ViewPayslipDto(
            payslip.PayslipId.Value,
            payslip.OwnerId.Value,
            payslip.Name,
            [.. payslip.Lines.Select(line => new ViewPayslipLineDto(ToDto(line.Line), line.Kind?.ToString(), line.IsNetPay))],
            payslip.TaxableIncome,
            payslip.NetPay))],
        [.. view.Lines.Select(ToDto)],
        new ViewTotalsDto(
            view.Totals.IncomePlanned,
            view.Totals.IncomeActual,
            view.Totals.ExpensesPlanned,
            view.Totals.ExpensesActual,
            view.Totals.NetPlanned,
            view.Totals.NetActual),
        members);

    private static ViewLineDto ToDto(ViewLine line) => new(
        line.LineId.Value,
        line.Name,
        line.CategoryId.Value,
        line.Direction.ToString(),
        line.Planned,
        line.Actual);
}

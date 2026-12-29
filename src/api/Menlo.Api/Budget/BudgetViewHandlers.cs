using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Home;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be read of a budget's views: each member's personal view and the household's, which is their sum. The JSON
/// endpoints call these, and so will the budget page.
/// </summary>
public sealed class BudgetViewHandlers(IBudgetContext context, IUserContext users, TimeProvider time)
{
    /// <summary>
    /// Reads the household view of a year: the sum of every member's personal view.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="proposalIds">The proposals to preview, first switched on first. None, or <see langword="null"/>,
    /// gives the stored plan. They are previewed once, so the household is exactly the sum of the previewed members.</param>
    /// <returns>The view, or why it can't be read: the year has no budget, or the budget has no such proposal.</returns>
    public async Task<Result<BudgetViewDto, BudgetError>> GetHouseholdAsync(
        int year,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<PlanPreview?, BudgetError> previewed = Preview(budget, proposalIds);
        if (previewed.IsFailure)
        {
            return previewed.Error;
        }

        PlanPreview? preview = previewed.Value;
        MemberActuals actuals = await context.ReadMemberActualsAsync(budget.Id, cancellationToken);
        List<UserId> members = await MembersOfAsync(budget, actuals, cancellationToken);
        List<BudgetView> views = [.. members.Select(member => BudgetView.Personal(budget, member, actuals, preview))];
        Dictionary<UserId, string> names = await users.Users.AsNoTracking().ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);

        return ToDto(
            year,
            BudgetView.Household(views),
            [.. views.Select(view => new MemberNetDto(
                view.MemberId!.Value.Value,
                names.GetValueOrDefault(view.MemberId.Value) ?? "Member",
                view.Totals.NetPlanned,
                view.Totals.NetActual,
                view.Totals.StoredNetPlanned))]);
    }

    /// <summary>
    /// Reads one member's personal view of a year.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="userId">The member's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="proposalIds">The proposals to preview, first switched on first. None, or <see langword="null"/>,
    /// gives the stored plan.</param>
    /// <returns>The view, or why it can't be read: the year has no budget, the member hasn't signed in, or the budget
    /// has no such proposal.</returns>
    public async Task<Result<BudgetViewDto, BudgetError>> GetMemberAsync(
        int year,
        Guid userId,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UserId member = new(userId);
        if (!await users.Users.AsNoTracking().AnyAsync(user => user.Id == member, cancellationToken))
        {
            return new MemberNotFoundError(member);
        }

        Result<PlanPreview?, BudgetError> previewed = Preview(budget, proposalIds);
        if (previewed.IsFailure)
        {
            return previewed.Error;
        }

        MemberActuals actuals = await context.ReadMemberActualsAsync(budget.Id, cancellationToken);

        return ToDto(year, BudgetView.Personal(budget, member, actuals, previewed.Value), null);
    }

    /// <summary>
    /// Reads a month of the household view as a table: the sum of every member's share of each line, with the actual
    /// they paid or received.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="proposalIds">The proposals to preview, first switched on first. None, or <see langword="null"/>,
    /// gives the stored plan.</param>
    /// <returns>The table, or why it can't be read: the month isn't a month, the year has no budget, or the budget has no
    /// such proposal.</returns>
    public async Task<Result<MonthTableDto, BudgetError>> GetHouseholdMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<PlanPreview?, BudgetError> previewed = Preview(budget, proposalIds);
        if (previewed.IsFailure)
        {
            return previewed.Error;
        }

        MemberActuals actuals = await context.ReadMemberActualsAsync(budget.Id, cancellationToken);
        List<UserId> members = await MembersOfAsync(budget, actuals, cancellationToken);
        BudgetView household = BudgetView.Household([.. members.Select(member => BudgetView.Personal(budget, member, actuals, previewed.Value))]);

        return MonthOf(budget, year, month, household, actuals);
    }

    /// <summary>
    /// Reads a month of one member's view as a table: their share of each line they pay part of, with the actual they
    /// paid or received.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="userId">The member's ID.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="proposalIds">The proposals to preview, first switched on first. None, or <see langword="null"/>,
    /// gives the stored plan.</param>
    /// <returns>The table, or why it can't be read: the month isn't a month, the year has no budget, the member hasn't
    /// signed in, or the budget has no such proposal.</returns>
    public async Task<Result<MonthTableDto, BudgetError>> GetMemberMonthAsync(
        int year,
        Guid userId,
        int month,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UserId member = new(userId);
        if (!await users.Users.AsNoTracking().AnyAsync(user => user.Id == member, cancellationToken))
        {
            return new MemberNotFoundError(member);
        }

        Result<PlanPreview?, BudgetError> previewed = Preview(budget, proposalIds);
        if (previewed.IsFailure)
        {
            return previewed.Error;
        }

        MemberActuals actuals = await context.ReadMemberActualsAsync(budget.Id, cancellationToken);

        return MonthOf(budget, year, month, BudgetView.Personal(budget, member, actuals, previewed.Value), actuals);
    }

    /// <summary>
    /// Reads how the current month is going, from the stored plan and what is recorded: what it is heading for, for the
    /// household and for each member, and what in the year's budget needs the household. The members' nets add up to the
    /// household's. Everything comes from one read of the budget and its payments.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>How the month is going, with the members by name, or why it can't be read: the year has no budget.</returns>
    public async Task<Result<MonthOutlook, BudgetError>> GetOutlookAsync(CancellationToken cancellationToken)
    {
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        BudgetAggregate? budget = await context.LoadBudgetAsync(currentMonth.Year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(currentMonth.Year);
        }

        int month = currentMonth.Month;
        MemberActuals actuals = await context.ReadMemberActualsAsync(budget.Id, cancellationToken);
        IReadOnlyDictionary<UserId, string> names = await ReadMemberNamesAsync(budget, actuals, cancellationToken);
        List<BudgetView> members = [.. names.Keys.Select(member => BudgetView.Personal(budget, member, actuals))];
        BudgetView household = BudgetView.Household(members);

        ExpectedNets nets = new(
            ExpectedNet.ForHousehold(household, budget.Categories, actuals.Household, month),
            [
                .. members
                    .Select(view => new MemberExpectedNet(
                        view.MemberId!.Value.Value,
                        names[view.MemberId.Value],
                        ExpectedNet.ForMember(view, household, budget, actuals, month)))
                    .OrderBy(member => member.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(member => member.MemberId)
            ]);

        return new MonthOutlook(nets, BudgetAttention.Of(budget, actuals.Household, currentMonth));
    }

    private MonthTableDto MonthOf(BudgetAggregate budget, int year, int month, BudgetView view, MemberActuals actuals) =>
        MonthTableDto.From(MonthTable.ForView(
            year,
            month,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            budget.Categories,
            view.TableLines,
            actuals.Household));

    // The preview of the proposals, once, or none for the stored plan
    private Result<PlanPreview?, BudgetError> Preview(BudgetAggregate budget, IReadOnlyList<Guid>? proposalIds)
    {
        if (proposalIds is not { Count: > 0 })
        {
            return Result.Success<PlanPreview?, BudgetError>(null);
        }

        Result<PlanPreview, BudgetError> previewed = budget.Preview(
            proposalIds.Select(proposal => new ProposalId(proposal)),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));

        return previewed.IsFailure
            ? previewed.Error
            : Result.Success<PlanPreview?, BudgetError>(previewed.Value);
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
            payslip.NetPay,
            payslip.StoredNetPay))],
        [.. view.Lines.Select(ToDto)],
        new ViewTotalsDto(
            view.Totals.IncomePlanned,
            view.Totals.IncomeActual,
            view.Totals.ExpensesPlanned,
            view.Totals.ExpensesActual,
            view.Totals.NetPlanned,
            view.Totals.NetActual,
            view.Totals.StoredIncomePlanned,
            view.Totals.StoredExpensesPlanned,
            view.Totals.StoredNetPlanned),
        members,
        [.. view.Unsorted.Select(unsorted => new ViewUnsortedDto(unsorted.CategoryId.Value, unsorted.Income, unsorted.Expenses))]);

    private static ViewLineDto ToDto(ViewLine line) => new(
        line.LineId.Value,
        line.Name,
        line.CategoryId.Value,
        line.Direction.ToString(),
        line.Planned,
        line.Actual,
        line.StoredPlanned,
        line.ProposalId?.Value);
}

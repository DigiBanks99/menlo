using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Lib.Budget.Errors;
using ModelContextProtocol;
using System.Globalization;

namespace Menlo.Api.Mcp;

/// <summary>
/// Reads a year's budgeted totals from the budget page's views, for <c>get_totals</c> and <c>preview_proposals</c>.
/// </summary>
public sealed class BudgetTotals(
    BudgetViewHandlers views,
    RentalViewHandlers rentals,
    RentalUnitHandlers rentalUnits,
    MemberHandlers members)
{
    /// <summary>Reads the totals of the household, every member who has signed in and every rental unit.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="proposalIds">The proposals to preview, in order. None gives the budget as it is.</param>
    /// <returns>The totals.</returns>
    /// <exception cref="McpException">The year has no budget, or no such proposal.</exception>
    public async Task<TotalsAnswer> ReadAllAsync(int year, CancellationToken cancellationToken, IReadOnlyList<Guid>? proposalIds = null)
    {
        IReadOnlyList<TotalsMonthItem> household = await ReadHouseholdAsync(year, cancellationToken, proposalIds);
        List<MemberTotalsItem> memberTotals = [];
        foreach (MemberDto member in await members.ListAsync(cancellationToken))
        {
            memberTotals.Add(await ReadMemberAsync(year, member.Id, member.DisplayName, cancellationToken, proposalIds));
        }

        List<RentalUnitTotalsItem> unitTotals = [];
        foreach (RentalUnitDto unit in await rentalUnits.ListAsync(cancellationToken))
        {
            unitTotals.Add(await ReadRentalUnitAsync(year, unit.Id, cancellationToken, proposalIds));
        }

        return new TotalsAnswer(year, household, memberTotals, unitTotals);
    }

    /// <summary>Reads the household's twelve months.</summary>
    public async Task<IReadOnlyList<TotalsMonthItem>> ReadHouseholdAsync(
        int year,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null) =>
        Months(Read(await views.GetHouseholdAsync(year, cancellationToken, proposalIds), year));

    /// <summary>Reads one member's twelve months.</summary>
    public async Task<MemberTotalsItem> ReadMemberAsync(int year, Guid memberId, CancellationToken cancellationToken) =>
        await ReadMemberAsync(
            year,
            memberId,
            (await members.ListAsync(cancellationToken)).FirstOrDefault(m => m.Id == memberId)?.DisplayName ?? "Member",
            cancellationToken,
            proposalIds: null);

    /// <summary>Reads one rental unit's twelve months.</summary>
    public async Task<RentalUnitTotalsItem> ReadRentalUnitAsync(
        int year,
        Guid rentalUnitId,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null)
    {
        RentalViewDto view = Read(await rentals.GetAsync(year, rentalUnitId, cancellationToken, proposalIds), year);

        return new RentalUnitTotalsItem(
            view.RentalUnitId,
            view.Name,
            [.. view.Months.Select(m => new RentalTotalsMonthItem(m.Month, Rand(m.IncomePlanned), Rand(m.ExpensesPlanned), Rand(m.ProfitPlanned)))]);
    }

    /// <summary>What a read answered, or the failed call it comes to.</summary>
    /// <exception cref="McpException">The read was refused.</exception>
    public static T Read<T>(Result<T, BudgetError> read, int year)
    {
        if (read.IsSuccess)
        {
            return read.Value;
        }

        throw read.Error is BudgetNotFoundError
            ? BudgetImport.NoBudget(year)
            : new McpException($"{read.Error.Code}: {ToolList.Reason(read.Error)}");
    }

    private async Task<MemberTotalsItem> ReadMemberAsync(
        int year,
        Guid memberId,
        string name,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds) =>
        new(memberId, name, Months(Read(await views.GetMemberAsync(year, memberId, cancellationToken, proposalIds), year)));

    private static IReadOnlyList<TotalsMonthItem> Months(BudgetViewDto view) =>
        [.. Enumerable.Range(0, 12).Select(i => new TotalsMonthItem(
            i + 1,
            Rand(view.Totals.IncomePlanned[i]),
            Rand(view.Totals.ExpensesPlanned[i]),
            Rand(view.Totals.NetPlanned[i])))];

    private static string Rand(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);
}

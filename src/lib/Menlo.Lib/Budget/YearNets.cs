using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// One net across the year: income less expenses, for each month.
/// </summary>
/// <param name="MemberId">The member whose net it is, or <see langword="null"/> for the household's.</param>
/// <param name="Name">The member's name, or Household.</param>
/// <param name="Planned">The net the plan gives in each month, January first.</param>
/// <param name="Actual">The net with what was paid, the plan standing in where nothing is paid, in each month, January
/// first.</param>
/// <param name="FirstNegativeMonth">The first open month the planned net is below zero in, or <see langword="null"/>
/// when it stays at zero or above.</param>
public sealed record YearNet(
    UserId? MemberId,
    string Name,
    IReadOnlyList<decimal> Planned,
    IReadOnlyList<decimal> Actual,
    int? FirstNegativeMonth);

/// <summary>
/// The whole-year view of a budget: every member's net and the household's for each month, read from the personal and
/// household views, so each figure is the one the member sees there.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="FirstOpenMonth">The first month the plan can still change in, or 13 when the year is over.</param>
/// <param name="Nets">Every member's net, by name, then the household's.</param>
public sealed record YearNets(int Year, int FirstOpenMonth, IReadOnlyList<YearNet> Nets)
{
    /// <summary>The name the household's net goes by.</summary>
    public const string HouseholdName = "Household";

    /// <summary>
    /// Reads every member's net and the household's for each month of the year.
    /// </summary>
    /// <param name="budget">The budget, with its lines and payslips.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="actuals">What the year's payments add up to, by member.</param>
    /// <param name="members">The members, by name, whose nets are read.</param>
    /// <param name="preview">A plan preview to read the plan from, or <see langword="null"/> for the budget as it stands.</param>
    /// <returns>The nets.</returns>
    public static YearNets Read(
        Budget.Entities.Budget budget,
        DateOnly currentMonth,
        MemberActuals actuals,
        IEnumerable<KeyValuePair<UserId, string>> members,
        PlanPreview? preview = null)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(actuals);
        ArgumentNullException.ThrowIfNull(members);
        int firstOpen = BudgetCalendar.FirstOpenMonth(budget.Year, currentMonth);
        List<KeyValuePair<UserId, string>> ordered = [.. members.OrderBy(m => m.Value, StringComparer.OrdinalIgnoreCase)];
        List<BudgetView> views = [.. ordered.Select(m => BudgetView.Personal(budget, m.Key, actuals, preview))];

        List<YearNet> nets = [.. ordered.Select((m, i) => Net(m.Key, m.Value, views[i], firstOpen))];
        nets.Add(Net(null, HouseholdName, BudgetView.Household(views), firstOpen));

        return new YearNets(budget.Year, firstOpen, nets);
    }

    private static YearNet Net(UserId? member, string name, BudgetView view, int firstOpen)
    {
        IReadOnlyList<decimal> planned = view.Totals.NetPlanned;
        int? firstNegative = Enumerable.Range(firstOpen, Math.Max(0, PlanCalculator.MonthsInYear - firstOpen + 1))
            .Where(m => planned[m - 1] < 0)
            .Select(m => (int?)m)
            .FirstOrDefault();

        return new YearNet(member, name, planned, view.Totals.NetActual, firstNegative);
    }
}

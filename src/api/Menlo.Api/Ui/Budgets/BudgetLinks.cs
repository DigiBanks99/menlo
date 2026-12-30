using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// Addresses that open the budget page at one row, for links on other pages. The address opens what holds the row, and
/// ends with the row's id, so the browser scrolls to it.
/// </summary>
internal static class BudgetLinks
{
    /// <summary>The address of a trigger in the side rail.</summary>
    public static string Trigger(int year, Guid id) => $"{new BudgetQuery(year, BudgetRailSection.TriggersKey).Url()}#{TriggerRow(id)}";

    /// <summary>The address of a proposal in the side rail.</summary>
    public static string Proposal(int year, Guid id) => $"{new BudgetQuery(year, BudgetRailSection.ProposalsKey).Url()}#{ProposalRow(id)}";

    /// <summary>The address of a line in the year grid, with a month of its payments open under it.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="categories">The categories that hold the line, the top-level one first.</param>
    /// <param name="id">The line's ID.</param>
    public static string Line(int year, int month, IReadOnlyList<Guid> categories, Guid id) =>
        $"{Opened(year, categories).TogglePay(id, month)}#{LineRow(id)}";

    /// <summary>The address of a line in the year grid.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="categories">The categories that hold the line, the top-level one first.</param>
    /// <param name="id">The line's ID.</param>
    public static string Line(int year, IReadOnlyList<Guid> categories, Guid id) => $"{Opened(year, categories).Url()}#{LineRow(id)}";

    /// <summary>The address of a payslip in the year grid.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="categories">The categories that hold the payslip's row, the top-level one first.</param>
    /// <param name="id">The payslip's ID.</param>
    public static string Payslip(int year, IReadOnlyList<Guid> categories, Guid id) =>
        $"{Opened(year, categories).Url()}#{PayslipRow(id)}";

    /// <summary>The address of a year's home loan.</summary>
    /// <param name="year">The calendar year.</param>
    public static string HomeLoan(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/home-loan";

    /// <summary>The id of a trigger's row.</summary>
    public static string TriggerRow(Guid id) => $"trigger-{id}";

    /// <summary>The id of a proposal's row.</summary>
    public static string ProposalRow(Guid id) => $"proposal-{id}";

    /// <summary>The id of a line's row.</summary>
    public static string LineRow(Guid id) => $"line-{id}";

    /// <summary>The id of a payslip's row.</summary>
    public static string PayslipRow(Guid id) => $"payslip-{id}";

    /// <summary>The id of a payment's row, for the split of it that the row shows.</summary>
    public static string PaymentRow(Guid splitId) => $"payment-{splitId}";

    private static BudgetQuery Opened(int year, IReadOnlyList<Guid> categories) =>
        new(year, Open: string.Join(',', categories.Select(id => id.ToString())));
}

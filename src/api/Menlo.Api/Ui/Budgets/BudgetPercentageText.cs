using Menlo.Api.Budget;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// How the page says what a percentage line follows.
/// </summary>
public static class BudgetPercentageText
{
    /// <summary>A rate as it is typed and read, such as "10" or "32.8002".</summary>
    public static string Rate(decimal rate) => rate.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>A percentage as a sentence part, such as "10% of Net pay" or "32.8002% of Salary gross".</summary>
    public static string Of(PercentageDto percentage) => $"{Rate(percentage.Rate)}% of {percentage.BaseName}";
}

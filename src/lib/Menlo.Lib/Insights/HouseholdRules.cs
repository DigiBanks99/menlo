using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// The rules that look past the lines: at merchants without one, and at all costs against all income.
/// </summary>
internal static class HouseholdRules
{
    /// <summary>
    /// Finds the merchants that were paid in most of the last covered months without a line.
    /// </summary>
    public static IEnumerable<Finding> NoLineForIt(YearInView view)
    {
        HashSet<DateOnly> covered = [.. view.Covered];
        HashSet<DateOnly> last = [.. view.Covered.TakeLast(InsightRules.MerchantMonths)];

        IEnumerable<IGrouping<MerchantKey, (MerchantKey Key, DateOnly Month, UnsortedCost Cost)>> merchants = view.Years
            .SelectMany(year => year.UnsortedCosts.Select(cost => (
                Key: MerchantKey.Of(cost.Note),
                Month: new DateOnly(year.Year, cost.Month, 1),
                Cost: cost)))
            .Where(paid => !paid.Key.IsEmpty && covered.Contains(paid.Month))
            .GroupBy(paid => paid.Key);

        foreach (IGrouping<MerchantKey, (MerchantKey Key, DateOnly Month, UnsortedCost Cost)> merchant in merchants)
        {
            int months = merchant.GroupBy(paid => paid.Month).Count(month => last.Contains(month.Key) && month.Sum(paid => paid.Cost.Amount) > 0m);
            decimal thisYear = merchant.Where(paid => paid.Month.Year == view.Year).Sum(paid => paid.Cost.Amount);
            if (months < InsightRules.MerchantPaidIn || thisYear <= 0m)
            {
                continue;
            }

            UnsortedCost latest = merchant.OrderBy(paid => paid.Month).ThenBy(paid => paid.Cost.Day).Last().Cost;
            yield return new Finding(
                InsightKind.NoLineForIt,
                new Merchant(merchant.Key, latest.Note, latest.CategoryId),
                thisYear,
                Member: null,
                new Dictionary<FactName, decimal>
                {
                    [FactName.Recorded] = thisYear,
                    [FactName.MonthsPaid] = months,
                    [FactName.Months] = InsightRules.MerchantMonths
                });
        }
    }

    /// <summary>
    /// Finds whether costs rose by more than inflation and by more than income did, in percent and in rand.
    /// </summary>
    public static Finding? CostsOutgrowIncome(CostHistory costs, YearInView view)
    {
        IReadOnlyList<(CostMonth Now, CostMonth Before)> months = costs.Comparable(view.Year);
        if (view.Inflation is not { } inflation
            || months.Count < InsightRules.OutgrowingMonths
            || view.Years.FirstOrDefault(year => year.Year == view.Year - 1) is not { } yearBefore)
        {
            return null;
        }

        decimal now = months.Sum(month => month.Now.Amount);
        decimal before = months.Sum(month => month.Before.Amount);
        decimal incomeNow = months.Sum(month => YearInView.IncomeIn(view.Budget, view.Budget.Recorded.Household, month.Now.Month.Month));
        decimal incomeBefore = months.Sum(month => YearInView.IncomeIn(yearBefore, yearBefore.Recorded.Household, month.Now.Month.Month));
        decimal effect = now - before - (incomeNow - incomeBefore);
        if (!RiseRules.IsAbove(inflation, now, before) || incomeBefore <= 0m || now * incomeBefore <= incomeNow * before || effect <= 0m)
        {
            return null;
        }

        return new Finding(
            InsightKind.CostsOutgrowIncome,
            costs.About,
            effect,
            Member: null,
            new Dictionary<FactName, decimal>
            {
                [FactName.CostsPercent] = (now - before) / before * 100m,
                [FactName.IncomePercent] = (incomeNow - incomeBefore) / incomeBefore * 100m
            });
    }
}

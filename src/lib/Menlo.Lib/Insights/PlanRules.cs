using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// The rules for a line or an income that doesn't go as planned, or that does.
/// </summary>
internal static class PlanRules
{
    /// <summary>
    /// Finds the months in which a variable cost was high in both of the last two complete years. A plan that is as high
    /// in those months expects it, with a seasonal variation or without one.
    /// </summary>
    public static Finding? EveryYearAgain(LineHistory line, YearInView view)
    {
        if (line.Line is not { Type: LineType.Variable, IsSeasonal: false }
            || view.LastCompleteYear is not { } last
            || line.Costs.In(last) is not { Count: PlanCalculator.MonthsInYear } now
            || line.Costs.In(last - 1) is not { Count: PlanCalculator.MonthsInYear } before)
        {
            return null;
        }

        HashSet<int> pattern = [.. High(now).Intersect(High(before))];
        decimal usual = Usual(now, month => month.Amount);
        decimal usualBefore = Usual(before, month => month.Amount);
        decimal usualPlan = Usual(now, month => month.Planned);
        List<CostMonth> high =
        [
            .. now.Where(month => pattern.Contains(month.Month.Month)
                && month.Amount > usual * InsightRules.HighMonth
                && before[month.Month.Month - 1].Amount > usualBefore * InsightRules.HighMonth
                && month.Planned <= usualPlan * InsightRules.HighMonth)
        ];
        if (high.Count == 0)
        {
            return null;
        }

        decimal extra = high.Sum(month => month.Amount - usual);
        return new Finding(
            InsightKind.EveryYearAgain,
            line.Line,
            extra,
            Member: null,
            new Dictionary<FactName, decimal> { [FactName.ExtraAMonth] = extra / high.Count, [FactName.Months] = high.Count })
        {
            HighMonths = [.. high.Select(month => month.Month.Month)],
            CompleteYear = last
        };

        // The months outside the pattern are only known after this first look
        static IEnumerable<int> High(IReadOnlyList<CostMonth> year) =>
            year.Where(month => month.Amount > year.Average(other => other.Amount) * InsightRules.HighMonth).Select(month => month.Month.Month);

        decimal Usual(IReadOnlyList<CostMonth> year, Func<CostMonth, decimal> amount) => year.Where(month => !pattern.Contains(month.Month.Month)).Average(amount);
    }

    /// <summary>
    /// Finds a line that was worse than plan over both of the last two complete years.
    /// </summary>
    public static Finding? AlwaysWrong(LineHistory line, YearInView view)
    {
        if (view.LastCompleteYear is not { } last || Over(last) is not { } now || Over(last - 1) is not { } before)
        {
            return null;
        }

        return new Finding(
            InsightKind.PlanIsAlwaysWrong,
            line.Line,
            now,
            Member: null,
            new Dictionary<FactName, decimal> { [FactName.OverTheYearBefore] = before, [FactName.OverLastYear] = now })
        { CompleteYear = last };

        decimal? Over(int year)
        {
            IReadOnlyList<CostMonth> months = line.In(year);
            decimal planned = months.Sum(month => month.Planned);
            decimal recorded = months.Sum(month => month.Amount);
            return months.Count == PlanCalculator.MonthsInYear && !VarianceBands.Judge(LineDirection.Expense, planned, recorded).IsFine
                ? recorded - planned
                : null;
        }
    }

    /// <summary>
    /// Finds a variable cost that can't be cut and goes over its plan now and then. The line must have no pattern in its
    /// months, which the caller checks.
    /// </summary>
    public static Finding? Hurts(LineHistory line, YearInView view)
    {
        if (line.Line is not { Type: LineType.Variable, CanBeCut: false } || view.Covered.Count < InsightRules.HurtingMonths)
        {
            return null;
        }

        DateOnly first = view.Covered[^InsightRules.HurtingMonths];
        List<CostMonth> over =
        [
            .. line.Months.Where(month => month.Month >= first && !VarianceBands.Judge(LineDirection.Expense, month.Planned, month.Amount).IsFine)
        ];
        return over.Count < InsightRules.HurtingIn
            ? null
            : new Finding(
                InsightKind.CannotBeCutButHurts,
                line.Line,
                over.Sum(month => month.Amount - month.Planned),
                Member: null,
                new Dictionary<FactName, decimal> { [FactName.MonthsPaid] = over.Count, [FactName.Months] = InsightRules.HurtingMonths });
    }

    /// <summary>
    /// Finds a line that is planned in a few months of the year, but paid in most of them.
    /// </summary>
    public static Finding? HabitDiffers(LineHistory line, YearInView view)
    {
        IReadOnlyList<CostMonth> months = line.In(view.Year);
        int paid = months.Count(month => month.Amount > 0m);
        int planned = line.Line.Planned.Count(amount => amount > 0m);

        return months.Count < InsightRules.HabitMonths
            || paid * InsightRules.HabitOutOf < months.Count * InsightRules.HabitIn
            || planned > InsightRules.PlannedInAtMost
                ? null
                : new Finding(
                    InsightKind.PlanAndHabitDiffer,
                    line.Line,
                    months.Where(month => month.Planned == 0m).Sum(month => month.Amount),
                    Member: null,
                    new Dictionary<FactName, decimal> { [FactName.MonthsPaid] = paid, [FactName.MonthsPlanned] = planned });
    }

    /// <summary>
    /// Finds the members whose income was worse than plan for some covered months in a row. The effect counts the months
    /// of the year.
    /// </summary>
    public static IEnumerable<Finding> IncomeBelowPlan(YearInView view)
    {
        IEnumerable<UserId> members = view.Budget.Lines.SelectMany(line => line.PlannedByMember.Keys).Distinct();
        foreach (UserId member in members)
        {
            List<(DateOnly Month, decimal Below)> run = [];
            List<(DateOnly Month, decimal Below)> last = [];
            foreach (DateOnly month in view.Covered)
            {
                HistoryYear year = view.Years.Single(year => year.Year == month.Year);
                decimal planned = year.Lines.Sum(line => line.PlannedByMember.TryGetValue(member, out IReadOnlyList<decimal>? shares) ? shares[month.Month - 1] : 0m);
                decimal received = YearInView.IncomeIn(year, year.Recorded.For(member), month.Month);
                if (VarianceBands.Judge(LineDirection.Income, planned, received).IsFine)
                {
                    run = [];
                    continue;
                }

                run.Add((month, planned - received));
                if (run.Count >= InsightRules.IncomeMonths && month.Year == view.Year)
                {
                    last = run;
                }
            }

            if (last.Count > 0)
            {
                List<decimal> thisYear = [.. last.Where(month => month.Month.Year == view.Year).Select(month => month.Below)];
                yield return new Finding(
                    InsightKind.IncomeBelowPlan,
                    new MemberIncome(member, view.History.Members.GetValueOrDefault(member, "A member")),
                    thisYear.Sum(),
                    member,
                    new Dictionary<FactName, decimal> { [FactName.BelowAMonth] = thisYear.Average(), [FactName.Months] = last.Count });
            }
        }
    }

    /// <summary>
    /// Finds a line that is on plan or better.
    /// </summary>
    public static Finding? GoingWell(LineHistory line, YearInView view)
    {
        List<CostMonth> months = [.. line.Costs.In(view.Year).Where(month => month.Planned != 0m || month.Amount != 0m)];
        decimal planned = months.Sum(month => month.Planned);
        decimal recorded = months.Sum(month => month.Amount);
        VarianceBand band = VarianceBands.Judge(line.Line.Direction, planned, recorded);
        if (months.Count < InsightRules.GoingWellMonths || recorded == 0m || !band.IsFine)
        {
            return null;
        }

        return new Finding(
            InsightKind.GoingWell,
            line.Line,
            line.Line.Direction == LineDirection.Income ? recorded - planned : planned - recorded,
            Member: null,
            new Dictionary<FactName, decimal>
            {
                [FactName.Planned] = planned,
                [FactName.Recorded] = recorded,
                [FactName.Months] = months.Count,
                [FactName.MonthsAsPlanned] = months.Count(month => month.Amount == month.Planned)
            })
        { Band = band };
    }
}

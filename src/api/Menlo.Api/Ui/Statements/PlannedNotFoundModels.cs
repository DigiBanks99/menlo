using Menlo.Api.Budget;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Budgets;
using Menlo.Ui.Utilities;

namespace Menlo.Api.Ui.Statements;

/// <summary>
/// One planned line with nothing recorded.
/// </summary>
/// <param name="Url">Its month in the budget grid, where a payment or Nothing this month is recorded.</param>
/// <param name="Name">Its category and name.</param>
/// <param name="Planned">What it plans for the month.</param>
public sealed record PlannedNotFoundLineModel(string Url, string Name, string Planned);

/// <summary>
/// One month the statements cover.
/// </summary>
/// <param name="Title">The month, such as "March 2026".</param>
/// <param name="Lines">Its lines, in the order of the budget.</param>
public sealed record PlannedNotFoundMonthModel(string Title, IReadOnlyList<PlannedNotFoundLineModel> Lines);

/// <summary>
/// The "Planned, but not found" page.
/// </summary>
/// <param name="Year">The year, in words.</param>
/// <param name="CloseUrl">The address Close goes back to.</param>
/// <param name="Months">The covered months, latest first.</param>
/// <param name="Waiting">What the latest month that is over still waits for, one sentence each.</param>
/// <param name="Empty">What to say when there is no month to show, or null.</param>
/// <param name="BudgetUrl">Where to create the year's budget when there is none, or null.</param>
public sealed record PlannedNotFoundPageModel(
    string Year,
    string CloseUrl,
    IReadOnlyList<PlannedNotFoundMonthModel> Months,
    IReadOnlyList<string> Waiting,
    string? Empty,
    string? BudgetUrl)
{
    /// <summary>What the page is called, here and on the links to it.</summary>
    public const string Title = "Planned, but not found";

    /// <summary>What a covered month with no lines says.</summary>
    public const string NothingToReport = "Every planned line has a payment.";

    /// <summary>What the page lists.</summary>
    public const string Guide = "Lines with an amount planned and nothing recorded, in months your statements cover. Until you record something, the plan counts as the actual.";

    /// <summary>The page for a year that has no budget.</summary>
    public static PlannedNotFoundPageModel NoBudget(int year, string closeUrl) =>
        new(StatementsPresentation.Year(year), closeUrl, [], [], $"There is no {StatementsPresentation.Year(year)} budget yet.", StatementsUrls.Budget(year));

    /// <summary>The page for a report, with the lines named as the plan names them.</summary>
    public static PlannedNotFoundPageModel For(PlannedNotFoundReport report, PlanDto plan, IReadOnlyList<MemberDto> members, string closeUrl)
    {
        IReadOnlyList<BudgetPaymentTarget> targets = BudgetPaymentsLoader.TargetsOf(plan);

        return new PlannedNotFoundPageModel(
            StatementsPresentation.Year(report.Year),
            closeUrl,
            [.. report.Months.Select(month => new PlannedNotFoundMonthModel(BudgetPlanFormModel.MonthName(report.Year, month.Month), LinesOf(month)))],
            report.LatestMonth is { } latest
                ? [.. report.Missing.Select(account => StatementsPresentation.Waiting(account, StatementsPresentation.Member(members, account.MemberId.Value), latest))]
                : [],
            Empty(),
            null);

        string? Empty() => (report.Months.Count, report.HasStatements) switch
        {
            ( > 0, _) => null,
            (_, true) => $"No month of {StatementsPresentation.Year(report.Year)} is covered by finished statements yet.",
            _ => "No statements are imported yet."
        };

        List<PlannedNotFoundLineModel> LinesOf(PlannedNotFoundMonth month) =>
        [
            .. from target in targets
               join line in month.Lines on target.Value equals BudgetPaymentTarget.LineValue(line.LineId.Value)
               select new PlannedNotFoundLineModel(
                   new BudgetQuery(report.Year, Open: BudgetQuery.AllOpen, Pay: new BudgetPaymentsTarget(line.LineId.Value, month.Month).Value).Url(),
                   target.Label,
                   MoneyFormat.Rand(line.Planned))
        ];
    }
}

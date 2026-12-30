using Menlo.Api.Budget;
using Menlo.Api.Ui.Insights;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Statements;
using Menlo.Lib.Statements.Enums;
using Menlo.Ui.Components;

namespace Menlo.Api.Tests.Ui.Insights;

/// <summary>
/// How Insights puts a year in words. The household plans to keep R10 000 of its salary in every month.
/// </summary>
public sealed class InsightsPageModelTests
{
    private static readonly MemberDto Anna = new(Guid.NewGuid(), "Anna");
    private static readonly MemberDto Ben = new(Guid.NewGuid(), "Ben");
    private static readonly HistoryCategory Work = new(CategoryId.NewId(), "Work");
    private static readonly HistoryLine Salary = new(LineId.NewId(), "Salary", Work.Id, LineDirection.Income, LineType.Fixed, [.. Enumerable.Repeat(10_000m, 12)]);

    [Test]
    [Arguments(12_000, "You kept R 6 000 more than planned", "Better than plan. The largest reason is Salary (R 6 000). At the pace of the last three months, the year ends about R 24 000 ahead of plan.", MnlTone.Info)]
    [Arguments(10_000, "You are on plan", "You kept what you planned. At the pace of the last three months, the year ends on plan.", MnlTone.Success)]
    [Arguments(9_970, "You are on plan", "You kept R 90 less than planned. The largest difference is Salary (−R 90). At the pace of the last three months, the year ends about R 400 behind plan.", MnlTone.Success)]
    [Arguments(5_000, "You kept R 15 000 less than planned", "Well worse than plan. The largest reason is Salary (−R 15 000). At the pace of the last three months, the year ends about R 60 000 behind plan.", MnlTone.Error)]
    public void AYearIsPutInWords(int received, string title, string reasons, MnlTone tone)
    {
        InsightsYearModel year = Model([Year(2027, received, 1, 2, 3)], Cheque(Anna, 2027, 1, 3)).Year.ShouldNotBeNull();

        year.Months.ShouldBe("January to March");
        Plain(year.Title).ShouldBe(title);
        Plain(year.Reasons).ShouldBe(reasons);
        year.Tone.ShouldBe(tone);
    }

    [Test]
    public void OnlyThreeReasonsAndFourEffectsAreShown()
    {
        YearVerdict verdict = new(2027, true, [1], 0m, 5_000m, VarianceBand.WellWorse,
            [new("A", -2_000m), new("B", -1_500m), new("C", -1_000m), new("D", -800m), new("E", -200m), new("F", 500m)], null);

        InsightsYearModel year = InsightsYearModel.Of(verdict, []);

        year.Months.ShouldBe("January");
        Plain(year.Reasons).ShouldBe("Well worse than plan. The largest reasons were A (−R 2 000), B (−R 1 500) and C (−R 1 000).");
        year.Effects.Select(effect => effect.Name).ShouldBe(["A", "B", "C", "D"]);
    }

    [Test]
    public void MonthsSayWhatTheyWaitFor()
    {
        InsightsYearModel year = Model(
            [Year(2027, 10_000, 1, 2, 3, 4, 6)],
            Cheque(Anna, 2027, 1, 1),
            Cheque(Ben, 2027, 1, 3),
            Cheque(Anna, 2027, 4, 4) with { IsFinished = false },
            Cheque(Ben, 2027, 4, 4) with { IsFinished = false }).Year.ShouldNotBeNull();

        year.Waiting.ShouldBe(
        [
            "February to March wait for a statement: Anna's cheque account.",
            "April waits until these statements are finished: Anna's cheque account and Ben's cheque account.",
            "June waits for statements: Anna's cheque account and Ben's cheque account."
        ]);
    }

    [Test]
    public void UpToFourYearsAreSideBySide()
    {
        InsightsYears years = Model(
            [Year(2025, 10_000, 1), Year(2026, 9_000, 1), Year(2027, 11_000, 1)],
            Cheque(Anna, 2025, 1, 1), Cheque(Anna, 2026, 1, 1), Cheque(Anna, 2027, 1, 1)).Years.ShouldNotBeNull();

        years.IsPicker.ShouldBeFalse();
        years.Current.Name.ShouldBe("2027");
        years.Segments.ShouldBe(
        [
            new MnlSegment("2025", "2025", "/insights?year=2025", MnlTone.Success, "On plan"),
            new MnlSegment("2026", "2026", "/insights?year=2026", MnlTone.Warning, "Worse than plan"),
            new MnlSegment("2027", "2027", "/insights?year=2027", MnlTone.Info, "Better than plan")
        ]);
    }

    private static InsightsPageModel Model(IReadOnlyList<HistoryYear> years, params StatementDays[] statements)
    {
        HouseholdHistory history = new(new DateOnly(2027, 7, 1), years, new StatementCoverage(statements));
        InsightsQuery query = new();
        List<YearVerdict> verdicts = [.. history.CoveredYears.Select(covered => YearVerdict.Of(history, covered))];
        HistoryYear year = InsightsPageModel.YearOf(history, query).ShouldNotBeNull();
        YearStories stories = new(year, new YearResult(verdicts.Single(verdict => verdict.Year == year.Year), [], Inflation: null), [], []);
        return InsightsPageModel.Of(history, new ShownYear(stories, verdicts, InsightsRunModel.Going(year.Year)), [Anna, Ben], query, picked: false);
    }

    private static HistoryYear Year(int year, decimal received, params int[] months) => new(
        year,
        [Work],
        [Salary],
        MemberActuals.From(months.Select(month =>
            new MemberSplit(new UserId(Anna.Id), new ActualSplit(PaymentKind.IncomePayment, month, Salary.Id, null, received)))));

    private static StatementDays Cheque(MemberDto member, int year, int from, int to) => new(
        new UserId(member.Id), StatementLayout.ChequeAccount, new DateOnly(year, from, 1), new DateOnly(year, to, DateTime.DaysInMonth(year, to)), true);

    private static string Plain(string text) => text.Replace('\u00a0', ' ');
}

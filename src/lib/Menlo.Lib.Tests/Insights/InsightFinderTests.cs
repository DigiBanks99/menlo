using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Statements;
using Menlo.Lib.Statements.Enums;
using Shouldly;
using Finding = Menlo.Lib.Insights.Finding;

namespace Menlo.Lib.Tests.Insights;

/// <summary>
/// The rules for prices that rise and for what goes well, in 2028. Its salary is R20 000 a month, inflation is 4.5% and every
/// month from January 2026 to September 2028 is covered, unless a test says otherwise.
/// </summary>
public sealed class InsightFinderTests
{
    private const int Year = 2028;

    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly HistoryCategory Work = new(CategoryId.NewId(), "Work");
    private static readonly HistoryCategory Home = new(CategoryId.NewId(), "Home");
    private static readonly Inflation Prices = new(4.5m, new DateOnly(Year, 1, 1));

    [Test]
    [Arguments(1_045, false)]
    [Arguments(1_045.01, true)]
    public void AFixedLineIsAboveInflationByItsLatestMonth(decimal latest, bool found)
    {
        Finding finding = FindingOn(new Cost(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000).With(9, latest)));

        (finding.Kind == InsightKind.AboveInflation).ShouldBe(found);
    }

    [Test]
    public void ARiseFromR780ToR850IsFoundHoweverSmall()
    {
        Finding finding = FindingOn(new Cost(LineType.Fixed, Every(780), Every(780), Only(9, 780).With(8, 850).With(9, 850)));

        finding.Kind.ShouldBe(InsightKind.AboveInflation);
        finding.Effect.ShouldBe(140);
        finding[FactName.AMonthNow].ShouldBe(850);
        finding[FactName.AMonthBefore].ShouldBe(780);
        finding[FactName.RisePercent]!.Value.ShouldBe(8.97m, 0.01m);
        finding[FactName.InflationAMonth].ShouldBe(35.1m);
        finding[FactName.RestAMonth].ShouldBe(34.9m);
        finding[FactName.SavingAYear].ShouldBe(418.8m);
    }

    [Test]
    [Arguments(new double[] { 1_100, 1_050, 1_100, 1_050, 990, 990 }, true)]
    [Arguments(new double[] { 1_300, 1_050, 1_100, 990, 990, 990 }, false)]
    [Arguments(new double[] { 1_050, 1_040, 1_050, 1_040, 1_050, 1_040 }, false)]
    [Arguments(new double[] { 1_050, 1_040, 1_050, 1_040, 1_050, 1_041 }, true)]
    [Arguments(new double[] { 1_300, 1_100, 1_200, 1_100, 1_250 }, false)]
    public void AVariableLineIsAboveInflationOverSixMonthsAndInTwoThirdsOfThem(double[] thisYear, bool found)
    {
        Cost cost = new(LineType.Variable, null, Every(1_000), Recorded(thisYear));

        (FindingFor(cost, coveredTo: thisYear.Length)?.Kind == InsightKind.AboveInflation).ShouldBe(found);
    }

    [Test]
    public void AMonthWithNothingRecordedCountsOnlyForAVariableLine()
    {
        decimal?[] missed = Only(9, 1_200).With(3, null);

        FindingOn(new Cost(LineType.Variable, Every(1_000), Every(1_000), missed)).Effect.ShouldBe(9_600 - 9_000);
        FindingOn(new Cost(LineType.Fixed, Every(1_190), Every(1_100), missed) { Planned = 1_200 }).Effect.ShouldBe(8 * 100);
    }

    [Test]
    public void AMonthThatIsNotCoveredDoesNotCount()
    {
        Cost cost = new(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000).With(9, 9_000));

        FindingOn(cost, coveredTo: 8).Kind.ShouldBe(InsightKind.GoingWell);
    }

    [Test]
    public void AMonthWithUnsortedPaymentsOnTheCategoryDoesNotCount()
    {
        Cost cost = new(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000).With(9, 1_100));

        FindingOn(cost).Kind.ShouldBe(InsightKind.AboveInflation);
        FindingOn(cost, unsortedIn: 9).Kind.ShouldBe(InsightKind.GoingWell);
    }

    [Test]
    [Arguments(new double[] { 100, 103, 103, 103, 106, 106 }, true)]
    [Arguments(new double[] { 100, 103, 103, 103, 103, 103 }, false)]
    [Arguments(new double[] { 106, 103, 103, 103, 106, 106 }, false)]
    [Arguments(new double[] { 103, 106, 106, 106, 103, 103 }, false)]
    public void AFixedLineIsClimbingWhenItsLastTwoChangesWereUp(double[] thisYear, bool found)
    {
        Finding? finding = FindingFor(new Cost(LineType.Fixed, null, Every((decimal)thisYear[0]), Recorded(thisYear)), coveredTo: 6);

        (finding?.Kind == InsightKind.Climbing).ShouldBe(found);
    }

    [Test]
    public void TheChangesOfAClimbAreInTheLastTwoYearsAndTheLastOneIsInTheYear()
    {
        decimal?[] thisYear = Only(9, 103).With(8, 106).With(9, 106);

        Finding found = FindingOn(new Cost(LineType.Fixed, Every(100).From(10, 103), Every(103), thisYear));
        found.Kind.ShouldBe(InsightKind.Climbing);
        found.FromMonth.ShouldBe(new DateOnly(2026, 9, 1));
        found.ToMonth.ShouldBe(new DateOnly(Year, 8, 1));
        (found[FactName.From], found[FactName.To]).ShouldBe((100, 106));

        FindingOn(new Cost(LineType.Fixed, Every(100).From(9, 103), Every(103), thisYear)).Kind.ShouldNotBe(InsightKind.Climbing);
        FindingOn(new Cost(LineType.Fixed, Every(100).From(12, 103), Every(103).From(8, 106), Only(9, 106))).Kind.ShouldNotBe(InsightKind.Climbing);
    }

    [Test]
    [Arguments(new double[] { 960, 950, 940, 930, 970, 980, 990, 1_000, 1_010 }, true, 30)]
    [Arguments(new double[] { 970, 960, 940, 930, 950, 980, 990, 1_000, 1_010 }, true, 28)]
    [Arguments(new double[] { 970, 960, 950, 930, 940, 980, 990, 1_000, 1_010 }, false, 27)]
    [Arguments(new double[] { 950, 950, 950, 950, 950, 980, 990, 1_000, 1_010 }, false, 26)]
    public void AVariableLineIsClimbingWhenEnoughPairsOfItsLastMonthsRise(double[] thisYear, bool found, int pairs)
    {
        thisYear.Index().Sum(month => thisYear.Skip(month.Index + 1).Count(later => later > month.Item)).ShouldBe(pairs);

        // The year before is higher in total, except in the last three months, so nothing else is found
        Cost cost = new(LineType.Variable, null, Every(955), Recorded(thisYear)) { Planned = 970 };

        (FindingOn(cost).Kind == InsightKind.Climbing).ShouldBe(found);
    }

    [Test]
    public void AClimbThatCameLastYearTooIsASeason()
    {
        decimal?[] climb = Recorded(910, 920, 930, 940, 950, 960, 970, 980, 990);

        FindingOn(new Cost(LineType.Variable, null, climb.With(10, 900).With(11, 900).With(12, 900), climb)).Kind.ShouldBe(InsightKind.GoingWell);
    }

    [Test]
    public void WithNoLastYearTheEndOfAClimbIsComparedWithItsStart()
    {
        Cost cost = new(LineType.Variable, null, null, Recorded(910, 920, 930, 940, 950, 960, 970, 980, 990));

        Finding found = FindingOn(cost);
        found.Kind.ShouldBe(InsightKind.Climbing);
        found.Effect.ShouldBe((980 - 920) * 9);
        found.Member.ShouldBe(Anna);
        found[FactName.AMonthBefore].ShouldBeNull();

        FindingOn(cost with { IsSeasonal = true }).Kind.ShouldBe(InsightKind.GoingWell);
    }

    [Test]
    [Arguments(1_050, 9, false)]
    [Arguments(1_051, 9, true)]
    [Arguments(1_300, 7, true)]
    [Arguments(1_300, 6, false)]
    public void AFixedLineJumpsBeyondTheOnPlanBandForThreeMonths(int to, int coveredTo, bool found)
    {
        Finding finding = FindingOn(new Cost(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000).From(5, to).Take(9).ToArray()), coveredTo);

        (finding.Kind == InsightKind.Jump).ShouldBe(found);
        if (found)
        {
            finding.Effect.ShouldBe((to - 1_000) * (coveredTo - 4));
            finding.ToMonth.ShouldBe(new DateOnly(Year, 5, 1));
        }
    }

    [Test]
    public void AJumpThatWentBackIsNotOne() =>
        FindingFor(new Cost(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000).With(4, 1_300).With(5, 1_300).With(6, 1_300))).ShouldBeNull();

    [Test]
    public void AJumpAtTheEndOfAYearIsNewsInTheNextOne()
    {
        Finding found = FindingOn(new Cost(LineType.Fixed, Every(1_000), Every(1_000).From(11, 1_300), Only(9, 1_300)));

        found.Kind.ShouldBe(InsightKind.Jump);
        found.Effect.ShouldBe(300 * 9);
        found.ToMonth.ShouldBe(new DateOnly(2027, 11, 1));
    }

    [Test]
    public void ARiseThatCostsLessOverTheYearIsNotOne() =>
        FindingOn(new Cost(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 500).With(9, 1_100))).Kind.ShouldBe(InsightKind.GoingWell);

    [Test]
    [Arguments(LineType.Provision)]
    [Arguments(LineType.Event)]
    public void OnlyFixedAndVariableLinesRise(LineType type) =>
        FindingOn(new Cost(type, Every(1_000), Every(1_000), Only(9, 1_300)) { Planned = 1_300 }).Kind.ShouldBe(InsightKind.GoingWell);

    [Test]
    [Arguments(1_050, 3, true)]
    [Arguments(1_051, 3, false)]
    [Arguments(1_000, 2, false)]
    [Arguments(700, 3, true)]
    public void ALineGoesWellOnPlanOrBetterForThreeMonths(int recorded, int months, bool found) =>
        (FindingFor(new Cost(LineType.Provision, null, null, Only(months, recorded)), coveredTo: months) is not null).ShouldBe(found);

    [Test]
    public void ALineWithNothingRecordedDoesNotGoWell() =>
        FindingFor(new Cost(LineType.Variable, null, null, new decimal?[9])).ShouldBeNull();

    [Test]
    public void IncomeGoesWellWhenItIsHigher()
    {
        Story salary = Find(new Cost(LineType.Fixed, null, null, Only(9, 1_000)), salary: 22_000).Single(story => story.Findings[0].About.Name == "Salary");

        salary.Tab.ShouldBe(StoryTab.GoingWell);
        salary.Effect.ShouldBe(2_000 * 9);
        Plain(salary.Text.Title).ShouldBe("Salary is better than plan");
        Plain(salary.Text.Sentence).ShouldBe("You received R 18 000 more than planned so far.");
    }

    [Test]
    public void ARenamedLineIsFollowedAndKeepsItsKey()
    {
        Cost cost = new(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000).With(9, 1_100)) { NameBefore = "ADSL" };
        HouseholdHistory history = History(cost);

        Story story = InsightFinder.Find(history, Prices, Year).Single(s => s.Findings[0].About.Name == "Internet");
        story.Findings[0].Kind.ShouldBe(InsightKind.AboveInflation);
        story.Key.ShouldBe(history.Years[0].Lines[1].Id.Value.ToString());
        InsightFinder.Find(history, Prices, Year - 1).ShouldContain(s => s.Key == story.Key && s.Findings[0].About.Name == "ADSL");
    }

    [Test]
    public void TheMonthsBeforeALineStartedAreNoLastYear()
    {
        decimal?[] sinceAugust = [null, null, null, null, null, null, null, 400, 400, 400, 400, 400];

        FindingOn(new Cost(LineType.Variable, null, sinceAugust, Only(9, 400)) { Planned = 400, PlannedFrom = 8 }).Kind.ShouldBe(InsightKind.GoingWell);
    }

    [Test]
    public void TheMemberWithMoreThanHalfOfARiseIsBehindIt()
    {
        Cost cost = new(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_200));

        FindingOn(cost with { BensShare = 0.6m, BensShareBefore = 0.5m }).Member.ShouldBe(Ben);
        FindingOn(cost with { BensShare = 0.5m, BensShareBefore = 0.5m }).Member.ShouldBeNull();
        FindingOn(cost with { BensShare = 1m, BensShareBefore = 0m }).Member.ShouldBeNull();
        FindingOn(cost with { BensShare = 1m, BensShareBefore = 1m }).Member.ShouldBe(Ben);
    }

    [Test]
    public void OnlyWhoPaysChangedIsNoInsight() =>
        FindingOn(new Cost(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000)) { BensShare = 1m, BensShareBefore = 0m }).Kind.ShouldBe(InsightKind.GoingWell);

    [Test]
    [Arguments(1_100, StoryTab.WorthThinkingAbout)]
    [Arguments(1_099.99, StoryTab.KeepAnEyeOnIt)]
    public void AnEffectOfHalfAPercentOfIncomeIsWorthThinkingAbout(decimal latest, StoryTab tab)
    {
        // 0.5% of nine salaries of R20 000 is R900
        Story story = Find(new Cost(LineType.Variable, null, Every(1_000), Only(9, latest))).Single(s => s.Findings[0].About.Name == "Internet");

        story.Tab.ShouldBe(tab);
    }

    [Test]
    public void WithoutInflationOnlyTheOtherKindsAreFound()
    {
        FindingOn(new Cost(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000).With(9, 1_045.01m)), noInflation: true).Kind.ShouldBe(InsightKind.GoingWell);

        Finding jump = FindingOn(new Cost(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_300)), noInflation: true);
        jump.Kind.ShouldBe(InsightKind.Jump);
        jump[FactName.InflationAMonth].ShouldBeNull();
    }

    [Test]
    public void AYearWithoutABudgetOrACoveredMonthHasNoStories()
    {
        HouseholdHistory history = History(new Cost(LineType.Fixed, Every(1_000), Every(1_000), Only(9, 1_000)), coveredTo: 0);

        InsightFinder.Find(history, Prices, Year + 1).ShouldBeEmpty();
        InsightFinder.Find(history, Prices, Year).ShouldBeEmpty();
    }

    [Test]
    public void EachKindIsPutInSimpleSentences()
    {
        TextOn(new Cost(LineType.Fixed, Every(780), Every(780), Only(9, 780).With(8, 850).With(9, 850))).ShouldBe(
            "Internet rose faster than inflation | It costs R 850 a month, R 70 more than a year ago. That is 9%, and inflation was 4.5%. "
            + "| Inflation 35, The rest 35 | Most of the rise is in Anna's payments. "
            + "| Finding out why, or looking for a better price; Planning for it next year");

        TextOn(new Cost(LineType.Variable, null, Every(1_000), Recorded(1_300, 1_290, 1_280, 1_270, 1_260, 1_250, 1_240, 1_230, 1_220)) { Name = "Groceries" }).ShouldBe(
            "Groceries rose faster than inflation | They cost R 1 260 a month, R 260 more than a year ago. That is 26%, and inflation was 4.5%. "
            + "| Inflation 45, The rest 215 | Most of the rise is in Anna's payments. "
            + "| Going back to last year's level, at today's prices (2580); Planning for it next year");

        TextOn(new Cost(LineType.Fixed, Every(99), Every(99).From(3, 102), Only(9, 102).From(3, 105).Take(9).ToArray())).ShouldBe(
            "Internet keeps going up | It went from R 99 a month in February 2027 to R 105 in March 2028. | Inflation 3 | Most of the rise is in Anna's payments. "
            + "| Finding out why, or looking for a better price; Planning for it next year");

        TextOn(new Cost(LineType.Fixed, Every(4_000), Every(4_000), Only(9, 4_000).From(3, 5_000).Take(9).ToArray())
        {
            Name = "School fees",
            Planned = 4_000,
            KnownChanges = [new KnownChange(3, 7m, null), new KnownChange(3, null, 720m, "The new school")]
        }).ShouldBe(
            "School fees went up and stayed up | They went from R 4 000 to R 5 000 in March. | Inflation 180, The rest 820 "
            + "| Most of the rise is in Anna's payments. It has a yearly change of 7% in March. Its plan went up by R 720 in March, because of \"The new school\". "
            + "| Finding out why, or looking for a better price; Planning for it next year");
    }

    [Test]
    [Arguments("Home loan", 1_000, "Home loan is on plan", "You paid what you planned in all 9 months.")]
    [Arguments("Gifts", 1_004, "Gifts are on plan", "You spent R 40 more than planned so far, which is close to the plan.")]
    [Arguments("Gifts", 996, "Gifts are on plan", "You spent R 40 less than planned so far, which is close to the plan.")]
    [Arguments("Fuel", 700, "Fuel is better than plan", "You spent R 2 704 less than planned so far.")]
    public void WhatGoesWellSaysWhy(string name, int recorded, string title, string sentence)
    {
        decimal?[] year = Only(9, recorded).With(1, recorded == 1_000 ? 1_000 : recorded + (recorded == 700 ? -4 : recorded > 1_000 ? 4 : -4));

        StoryText text = Find(new Cost(LineType.Provision, null, null, year) { Name = name }).Single(s => s.Findings[0].About.Name == name).Text;

        Plain(text.Title).ShouldBe(title);
        Plain(text.Sentence).ShouldBe(sentence);
        text.Options.ShouldBeEmpty();
        text.Meaning.ShouldBeNull();
    }

    [Test]
    public void AYearThatIsOverIsToldInThePastTense()
    {
        HouseholdHistory history = History(new Cost(LineType.Variable, Every(1_000), Every(1_300), Only(9, 1_300)) { Planned = 1_300 });

        Plain(InsightFinder.Find(history, Prices, Year - 1).Single(s => s.Findings[0].About.Name == "Internet").Text.Sentence)
            .ShouldBe("It cost R 1 300 a month, R 300 more than a year before. That is 30%, and inflation was 4.5%.");
        Plain(InsightFinder.Find(history, Prices, Year - 1).Single(s => s.Findings[0].About.Name == "Salary").Text.Title).ShouldBe("Salary was on plan");
    }

    private static string TextOn(Cost cost)
    {
        StoryText text = Find(cost).Single(story => story.Findings[0].About.Name == cost.Name).Text;
        return Plain(string.Join(
            " | ",
            text.Title,
            text.Sentence,
            string.Join(", ", text.Parts.Select(part => $"{part.Name} {part.Amount:0}")),
            text.Meaning,
            string.Join("; ", text.Options.Select(option => option.Text + (option.SavesAYear is { } saves ? $" ({saves:0})" : "")))));
    }

    private static Finding FindingOn(Cost cost, int coveredTo = 9, int? unsortedIn = null, bool noInflation = false) =>
        FindingFor(cost, coveredTo, unsortedIn, noInflation).ShouldNotBeNull();

    private static Finding? FindingFor(Cost cost, int coveredTo = 9, int? unsortedIn = null, bool noInflation = false) =>
        InsightFinder.Find(History(cost, coveredTo, unsortedIn), noInflation ? null : Prices, Year)
            .SingleOrDefault(story => story.Findings[0].About.Name == cost.Name)?.Findings.Single();

    private static IReadOnlyList<Story> Find(Cost cost, decimal salary = 20_000) => InsightFinder.Find(History(cost, salary: salary), Prices, Year);

    private static HouseholdHistory History(Cost cost, int coveredTo = 9, int? unsortedIn = null, decimal salary = 20_000)
    {
        List<HistoryYear> years = [];
        HistoryLine? before = null;
        foreach ((int index, decimal?[]? recorded) in new[] { cost.TwoYearsAgo, cost.LastYear, cost.ThisYear }.Index())
        {
            int year = Year - 2 + index;
            HistoryLine pay = new(LineId.NewId(), "Salary", Work.Id, LineDirection.Income, LineType.Fixed, [.. Enumerable.Repeat(20_000m, 12)]);
            HistoryLine? line = recorded is null ? null : new(
                LineId.NewId(),
                year < Year ? cost.NameBefore ?? cost.Name : cost.Name,
                Home.Id,
                LineDirection.Expense,
                cost.Type,
                [.. Enumerable.Range(1, 12).Select(month => index == 1 && month < cost.PlannedFrom ? 0m : cost.Planned)])
            {
                CopiedFrom = before?.Id,
                IsSeasonal = cost.IsSeasonal,
                CanBeCut = true,
                KnownChanges = cost.KnownChanges
            };

            List<MemberSplit> splits = [];
            for (int month = 1; month <= (year == Year ? 9 : 12); month++)
            {
                splits.Add(new MemberSplit(Anna, new ActualSplit(PaymentKind.IncomePayment, month, pay.Id, null, salary)));
                if (line is not null && recorded!.ElementAtOrDefault(month - 1) is { } amount)
                {
                    decimal bens = amount * (year == Year ? cost.BensShare : cost.BensShareBefore);
                    splits.Add(new MemberSplit(Anna, new ActualSplit(PaymentKind.ExpensePayment, month, line.Id, null, amount - bens)));
                    splits.Add(new MemberSplit(Ben, new ActualSplit(PaymentKind.ExpensePayment, month, line.Id, null, bens)));
                }
            }

            if (year == Year && unsortedIn is { } unsorted)
            {
                splits.Add(new MemberSplit(Anna, new ActualSplit(PaymentKind.ExpensePayment, unsorted, null, Home.Id, 100)));
            }

            years.Add(new HistoryYear(year, [Work, Home], line is null ? [pay] : [pay, line], MemberActuals.From(splits)));
            before = line;
        }

        return new HouseholdHistory(
            new DateOnly(Year, 10, 1),
            years,
            new StatementCoverage(coveredTo == 0
                ? []
                : [new StatementDays(Anna, StatementLayout.ChequeAccount, new DateOnly(2026, 1, 1), new DateOnly(Year, coveredTo, DateTime.DaysInMonth(Year, coveredTo)), true)]))
        {
            Members = new Dictionary<UserId, string> { [Anna] = "Anna", [Ben] = "Ben" }
        };
    }

    private static decimal?[] Every(decimal amount) => Only(12, amount);

    private static decimal?[] Only(int months, decimal amount) => [.. Enumerable.Repeat<decimal?>(amount, months)];

    private static decimal?[] Recorded(params double[] amounts) => [.. amounts.Select(amount => (decimal?)amount)];

    private static string Plain(string text) => text.Replace('\u00a0', ' ');

    // What is recorded on a line in each year, or null for a year without it. It plans the same amount in every month
    private sealed record Cost(LineType Type, decimal?[]? TwoYearsAgo, decimal?[]? LastYear, decimal?[] ThisYear)
    {
        public string Name { get; init; } = "Internet";
        public string? NameBefore { get; init; }
        public decimal Planned { get; init; } = 1_000;
        public int PlannedFrom { get; init; } = 1;
        public bool IsSeasonal { get; init; }
        public decimal BensShare { get; init; }
        public decimal BensShareBefore { get; init; }
        public IReadOnlyList<KnownChange> KnownChanges { get; init; } = [];
    }
}

internal static class RecordedAmounts
{
    public static decimal?[] With(this decimal?[] amounts, int month, decimal? amount)
    {
        decimal?[] changed = [.. amounts, .. new decimal?[Math.Max(0, month - amounts.Length)]];
        changed[month - 1] = amount;
        return changed;
    }

    public static decimal?[] From(this decimal?[] amounts, int month, decimal amount) =>
        [.. amounts.Select((before, index) => index + 1 < month ? before : amount)];
}

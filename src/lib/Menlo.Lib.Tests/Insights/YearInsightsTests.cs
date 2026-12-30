using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Menlo.Lib.Insights.Enums;
using Menlo.Lib.Statements.ValueObjects;
using Shouldly;
using Finding = Menlo.Lib.Insights.Finding;

namespace Menlo.Lib.Tests.Insights;

/// <summary>
/// The result that is kept of a year, and when the next night is due.
/// </summary>
public sealed class YearInsightsTests
{
    private static readonly DateTimeOffset At = new(2028, 10, 10, 0, 14, 0, TimeSpan.Zero);
    private static readonly UserId Anna = UserId.NewId();
    private static readonly YearVerdict Verdict = new(2028, false, [1, 2, 3], 9_000.5m, 10_000m, VarianceBand.Worse, [new NetEffect("Fuel", -999.5m)], -4_000m);

    public static IEnumerable<Func<InsightSubject>> Subjects() =>
    [
        () => new HistoryLine(LineId.NewId(), "Salary", CategoryId.NewId(), LineDirection.Income, LineType.Fixed, [1m, 2.5m])
        {
            CopiedFrom = LineId.NewId(),
            CanBeCut = true,
            PlannedByMember = new Dictionary<UserId, IReadOnlyList<decimal>> { [Anna] = [1m, 2.5m] },
            TypedAmounts = [new TypedAmount(1, 2.5m)],
            KnownChanges = [new KnownChange(7, 5m, null, "New job")]
        },
        () => new HistoryCategory(CategoryId.NewId(), "Fuel") { FullName = "Car / Fuel" },
        () => new Merchant(MerchantKey.Of("Toll Plaza 12"), "Toll Plaza 12", CategoryId.NewId()),
        () => new MemberIncome(Anna, "Anna"),
        () => new AllCosts()
    ];

    [Test]
    [MethodDataSource(nameof(Subjects))]
    public void AResultIsReadBackAsItWasKept(InsightSubject about)
    {
        Finding finding = new(InsightKind.Climbing, about, 120.25m, Anna, new Dictionary<FactName, decimal> { [FactName.From] = 10m, [FactName.To] = 20.125m })
        {
            HighMonths = [6, 7],
            CompleteYear = 2027,
            FromMonth = new DateOnly(2028, 1, 1),
            Band = VarianceBand.Better
        };
        StoryText text = new("Title", "Sentence", [new StoryPart("Inflation", 5m, true)], null, [new StoryOption("Save", 100m), new StoryOption("Wait")]) { Others = ["Another."], PossibleCauses = ["A guess"] };
        YearResult result = new(Verdict, [new Story("key", StoryTab.KeepAnEyeOnIt, 120.25m, [finding], text) { Line = finding.Line, IsNoticed = true, TextHash = "abc" }], new Inflation(4.5m, new DateOnly(2027, 1, 1)));

        YearResult read = InsightsJson.Read(InsightsJson.Write(result)).ShouldNotBeNull();

        InsightsJson.Write(read).ShouldBe(InsightsJson.Write(result));
        read.Verdict.Effects.ShouldBe(result.Verdict.Effects);
        read.Stories[0].Text.Options.ShouldBe(text.Options);
        read.Stories[0].Text.PossibleCauses.ShouldBe(["A guess"]);
        (read.Stories[0].IsNoticed, read.Stories[0].TextHash).ShouldBe((true, "abc"));
        read.Stories[0].Findings[0].Facts.ShouldBe(finding.Facts, ignoreOrder: true);
        read.Stories[0].Findings[0].Band.ShouldBe(VarianceBand.Better);
        read.Stories[0].Findings[0].About.Name.ShouldBe(about.Name);
        read.Stories[0].Findings[0].About.Value!.GetType().ShouldBe(about.Value!.GetType());
        read.Stories[0].Line?.Id.ShouldBe(finding.Line!.Id);
        read.Verdict.Difference.ShouldBe(-999.5m);
    }

    [Test]
    [Arguments("{}")]
    [Arguments("null")]
    [Arguments("""{"verdict":null,"stories":[],"inflation":null}""")]
    [Arguments("""{"stories":[{"key":"a","tab":"Elsewhere"}]}""")]
    public void AResultOfAnotherVersionCountsAsNone(string json) => InsightsJson.Read(json).ShouldBeNull();

    [Test]
    public void TextsAreReadBackAndThoseOfAnotherVersionCountAsNone()
    {
        WrittenText text = new("Title", "Sentence", "Meaning", ["Cause"], ["Option"]) { UsedFacts = ["F1", "F2"] };

        WrittenText read = InsightsJson.ReadTexts(InsightsJson.WriteTexts([text])).ShouldNotBeNull().ShouldHaveSingleItem();

        (read.Title, read.Sentence, read.Meaning).ShouldBe(("Title", "Sentence", "Meaning"));
        read.PossibleCauses.ShouldBe(["Cause"]);
        read.Options.ShouldBe(["Option"]);
        read.UsedFacts.ShouldBe(["F1", "F2"]);
        InsightsJson.ReadTexts("""[{"title":"Only this"}]""").ShouldBeNull();
    }

    [Test]
    public void AYearIsOutdatedOnlyWithAnotherFingerprint()
    {
        YearInsights kept = YearInsights.Of(new YearResult(Verdict, [], null), "a", At);

        kept.IsOutdated("a").ShouldBeFalse();
        kept.IsOutdated("b").ShouldBeTrue();

        kept.Replace(new YearResult(Verdict, [], null), "b", At.AddDays(1));
        kept.IsOutdated("b").ShouldBeFalse();
        kept.WorkedOutAt.ShouldBe(At.AddDays(1));
        Should.Throw<ArgumentException>(() => kept.Replace(new YearResult(Verdict with { Year = 2027 }, [], null), "c", At));
    }

    [Test]
    [Arguments(null, 1, true)]
    [Arguments(0, 1, false)]
    [Arguments(1, 1, true)]
    [Arguments(6, 7, false)]
    [Arguments(7, 7, true)]
    [Arguments(9, 7, true)]
    public void ANightIsDueWhenEnoughDaysWentBy(int? daysAgo, int everyDays, bool due)
    {
        DateOnly night = new(2028, 3, 2);

        InsightsRun.IsDue(daysAgo is { } days ? night.AddDays(-days) : null, night, everyDays).ShouldBe(due);
    }

    [Test]
    public void ARunThatEndedEarlyLeftOutTheYearsItDidNotGetTo()
    {
        InsightsRun.Asked(2028, At, At, InsightsRunOutcome.Completed, []).LeftOut(2028).ShouldBeFalse();
        InsightsRun failed = InsightsRun.OfNight(new DateOnly(2028, 10, 10), At, At, InsightsRunOutcome.TimedOut, [2028]);

        failed.LeftOut(2028).ShouldBeFalse();
        failed.LeftOut(2027).ShouldBeTrue();
    }
}

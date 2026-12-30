using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Statements;
using Menlo.Lib.Statements.Enums;
using Shouldly;

namespace Menlo.Lib.Tests.Insights;

/// <summary>
/// When a year has to be worked out again. The household has a budget for 2027 and 2028, and January to March are covered
/// in both.
/// </summary>
public sealed class YearFingerprintTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly HistoryCategory Home = new(CategoryId.NewId(), "Home");
    private static readonly HistoryCategory Food = new(CategoryId.NewId(), "Food");
    private static readonly HistoryLine Rent = new(LineId.NewId(), "Rent", Home.Id, LineDirection.Expense, LineType.Fixed, Every(5_000));
    private static readonly HistoryLine Salary = new(LineId.NewId(), "Salary", Home.Id, LineDirection.Income, LineType.Fixed, Every(20_000))
    {
        PlannedByMember = new Dictionary<UserId, IReadOnlyList<decimal>> { [Anna] = Every(12_000), [Ben] = Every(8_000) },
        TypedAmounts = [new TypedAmount(1, 19_000), new TypedAmount(2, 20_000)],
        KnownChanges = [new KnownChange(3, 5, null), new KnownChange(7, null, 200, "New job")]
    };

    private static readonly Inflation Prices = new(4.5m, new DateOnly(2028, 1, 1));
    private static readonly HouseholdHistory Before = History(new DateOnly(2028, 4, 1), [Year(2027), Year(2028)], coveredTo: 3);

    private static readonly string Fingerprint = YearFingerprint.Of(Before, Prices, 2028);

    public static IEnumerable<Func<(string What, HouseholdHistory History)>> Changes() =>
    [
        () => ("a payment", With(Year(2028, Paid(2, 5_001)))),
        () => ("another payer", With(Year(2028, Paid(2, 5_000, Ben)))),
        () => ("a payment of R0", With(Year(2028, Paid(1, 5_000), Paid(2, 5_000), Paid(3, 0)))),
        () => ("an unsorted payment", With(Year(2028, Paid(2, 5_000), Unsorted(2)))),
        () => ("a merchant's payment", With(Year(2028) with { UnsortedCosts = [new UnsortedCost(2, 1, Food.Id, "Shop", 100)] })),
        () => ("a plan", With(Year(2028) with { Lines = [Rent with { Planned = [.. Every(5_000).Take(11), 6_000] }, Salary] })),
        () => ("a line's type", With(Year(2028) with { Lines = [Rent with { CanBeCut = true }, Salary] })),
        () => ("a known rise", With(Year(2028) with { Lines = [Rent, Salary with { KnownChanges = [] }] })),
        () => ("a name", With(Year(2028) with { Categories = [Home with { Name = "House" }, Food] })),
        () => ("a covered month", History(Before.CurrentMonth, Before.Years, coveredTo: 2)),
        () => ("the year before", History(Before.CurrentMonth, [Year(2027, Paid(1, 4_000)), Year(2028)], coveredTo: 3)),
        () => ("the end of the year", Before with { CurrentMonth = new DateOnly(2029, 1, 1) }),
        () => ("a member's name", Before with { Members = new Dictionary<UserId, string> { [Anna] = "Anna", [Ben] = "Benjamin" } })
    ];

    public static IEnumerable<Func<(string What, HouseholdHistory History)>> SameThings() =>
    [
        () => ("nothing", With(Year(2028))),
        () => ("the order it is read in", History(
            Before.CurrentMonth,
            [
                Year(2028) with
                {
                    Categories = [Food, Home],
                    Lines =
                    [
                        Salary with
                        {
                            PlannedByMember = new Dictionary<UserId, IReadOnlyList<decimal>> { [Ben] = Every(8_000), [Anna] = Every(12_000) },
                            TypedAmounts = [.. Salary.TypedAmounts.Reverse()],
                            KnownChanges = [.. Salary.KnownChanges.Reverse()]
                        },
                        Rent
                    ]
                },
                Year(2027)
            ],
            coveredTo: 3)),
        () => ("a payment in a month that isn't covered", With(Year(2028, Paid(1, 5_000), Paid(2, 5_000), Paid(3, 5_000), Paid(4, 900), Unsorted(4)))),
        () => ("the next month", Before with { CurrentMonth = new DateOnly(2028, 5, 1) }),
        () => ("the next year's budget", History(Before.CurrentMonth, [.. Before.Years, Year(2029)], coveredTo: 3))
    ];

    [Test]
    [MethodDataSource(nameof(Changes))]
    public void ItChangesWithWhatTheYearIsWorkedOutFrom(string what, HouseholdHistory history) =>
        YearFingerprint.Of(history, Prices, 2028).ShouldNotBe(Fingerprint, what);

    [Test]
    [MethodDataSource(nameof(SameThings))]
    public void ItStaysTheSameWithEverythingElse(string what, HouseholdHistory history) =>
        YearFingerprint.Of(history, Prices, 2028).ShouldBe(Fingerprint, what);

    [Test]
    public void ItChangesWithInflationAndTheRules()
    {
        YearFingerprint.Of(Before, Prices with { Percent = 4.6m }, 2028).ShouldNotBe(Fingerprint);
        YearFingerprint.Of(Before, null, 2028).ShouldNotBe(Fingerprint);
        YearFingerprint.Of(Before, Prices, 2028, rules: InsightRules.Version + 1).ShouldNotBe(Fingerprint);
    }

    [Test]
    public void ItChangesWithWhoWritesTheStories()
    {
        StoryAuthor author = new("model", 1);
        string written = YearFingerprint.Of(Before, Prices, 2028, author);

        written.ShouldNotBe(Fingerprint);
        YearFingerprint.Of(Before, Prices, 2028, author with { Model = "other" }).ShouldNotBe(written);
        YearFingerprint.Of(Before, Prices, 2028, author with { PromptVersion = 2 }).ShouldNotBe(written);
        YearFingerprint.Of(Before, Prices, 2028, author).ShouldBe(written);
    }

    [Test]
    public void AChangeLeavesTheYearsBeforeItAsTheyAre() =>
        YearFingerprint.Of(With(Year(2028, Paid(2, 1))), Prices, 2027).ShouldBe(YearFingerprint.Of(Before, Prices, 2027));

    private static HouseholdHistory With(HistoryYear year) => History(Before.CurrentMonth, [Before.Years[0], year], coveredTo: 3);

    private static HouseholdHistory History(DateOnly currentMonth, IReadOnlyList<HistoryYear> years, int coveredTo) => new(
        currentMonth,
        years,
        new StatementCoverage(
        [
            .. new[] { 2027, 2028 }.Select(year => new StatementDays(
                Anna, StatementLayout.ChequeAccount, new DateOnly(year, 1, 1), new DateOnly(year, coveredTo, DateTime.DaysInMonth(year, coveredTo)), true))
        ]))
    {
        Members = new Dictionary<UserId, string> { [Anna] = "Anna", [Ben] = "Ben" }
    };

    private static HistoryYear Year(int year) => Year(year, Paid(1, 5_000), Paid(2, 5_000), Paid(3, 5_000));

    private static HistoryYear Year(int year, params MemberSplit[] splits) => new(year, [Home, Food], [Rent, Salary], MemberActuals.From(splits));

    private static MemberSplit Paid(int month, decimal amount, UserId? by = null) =>
        new(by ?? Anna, new ActualSplit(PaymentKind.ExpensePayment, month, Rent.Id, null, amount));

    private static MemberSplit Unsorted(int month) => new(Anna, new ActualSplit(PaymentKind.ExpensePayment, month, null, Food.Id, 100));

    private static decimal[] Every(decimal amount) => [.. Enumerable.Repeat(amount, 12)];
}

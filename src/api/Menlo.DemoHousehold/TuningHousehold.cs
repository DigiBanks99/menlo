using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Insights;
using static Menlo.DemoHousehold.Amounts;

namespace Menlo.DemoHousehold;

/// <summary>
/// The household for tuning the rules and the model's texts. Every name and amount is made up.
/// </summary>
internal static class TuningHousehold
{
    private const int LastYear = 1;
    private const int ThisYear = 0;

    private static readonly int[] Winter = [6, 7, 8];
    private static readonly decimal[] HighWinter = Every(2_000m).But((6, 2_700m), (7, 2_700m), (8, 2_700m));

    public static HouseholdScript Script { get; } = new(
        Lines:
        [
            new("Income", "Salary, Member A", LineType.Fixed, Account.ChequeA, "ACME WIDGETS SALARY", 25,
                OnPlan(33_000m), OnPlan(34_500m), OnPlan(36_200m), OnPlan(38_000m), OnPlan(40_900m))
            { IsIncome = true },

            // Income below plan: three months in a row
            new("Income", "Salary, Member B", LineType.Fixed, Account.ChequeB, "BLUE HARBOUR SALES PAY", 25,
                OnPlan(19_500m), OnPlan(20_300m), OnPlan(21_100m), OnPlan(22_000m),
                new(Every(23_000m), Every(23_000m).But((7, 20_355m), (8, 20_355m), (9, 20_355m))))
            { IsIncome = true },

            // Going well
            new("Home", "Home loan", LineType.Fixed, Account.ChequeA, "HOME LOAN REPAYMENT", 1,
                OnPlan(11_500m), OnPlan(11_500m), OnPlan(11_500m), OnPlan(11_500m), OnPlan(11_500m)),

            // Every year again: 35% higher in winter, with the same amount planned every month
            new("Home", "Electricity", LineType.Variable, Account.ChequeB, "CITY PREPAID ELECTRICITY", 6,
                OnPlan(2_000m), OnPlan(2_000m), Year(2_175m, HighWinter), Year(2_175m, HighWinter), Year(2_175m, HighWinter)),

            // Quiet: higher in winter, as planned
            new("Home", "Gas", LineType.Variable, Account.ChequeB, "GAS CYLINDER DEPOT", 9,
                [.. Enumerable.Repeat(OnPlan(Every(400m).But((6, 800m), (7, 800m), (8, 800m))), 5)])
            { Season = new(Winter, 400m) },

            // Above inflation. The rise is too recent to have stayed for three months
            new("Home", "Internet", LineType.Fixed, Account.CardA, "FIBRELINK INTERNET", 3,
                OnPlan(780m), OnPlan(780m), OnPlan(780m), OnPlan(780m), OnPlan(Every(780m).From(8, 850m))),

            // Plan is always wrong: two complete years
            new("Home", "House maintenance", LineType.Provision, Account.ChequeA, "HANDY HOME REPAIRS", 18,
                new(Every(1_000m), Only((3, 4_000m), (8, 5_000m), (11, 3_000m))),
                new(Every(1_000m), Only((2, 5_000m), (7, 3_500m), (10, 2_500m))),
                new(Every(1_000m), Only((1, 3_100m), (4, 6_400m), (9, 5_200m), (12, 3_400m))),
                new(Every(1_000m), Only((3, 7_250m), (6, 4_800m), (8, 1_950m), (11, 4_750m))),
                new(Every(1_000m), Only((2, 4_300m), (5, 2_900m), (8, 2_800m)))),

            // Above inflation: 17% over the year, in no order
            new("Food", "Groceries", LineType.Variable, Account.ChequeB, "CORNER GROCER", 4,
                OnPlan(6_000m), OnPlan(6_200m), OnPlan(6_400m), OnPlan(6_600m),
                Year(7_700m, 7_900m, 7_550m, 7_800m, 7_650m, 7_850m, 7_600m, 7_750m, 7_700m, 7_698m, 7_720m, 7_720m, 7_720m))
            { Payments = 4 },

            // Climbing: a little more every month
            new("Food", "Take-aways", LineType.Variable, Account.ChequeB, "PIZZA CORNER", 16,
                OnPlan(1_000m), OnPlan(1_000m), OnPlan(1_000m), OnPlan(1_000m),
                Year(1_100m, 1_020m, 1_060m, 1_100m, 1_140m, 1_180m, 1_220m, 1_260m, 1_300m, 1_340m, 1_380m, 1_420m, 1_460m))
            { CanBeCut = true },

            // Quiet: only swings
            new("Food", "Household goods", LineType.Variable, Account.CardA, "HOMEWARE BARN", 13,
                Year(1_000m, 880m, 1_130m, 960m, 1_240m, 790m, 1_050m, 1_170m, 830m, 1_010m, 920m, 1_190m, 830m),
                Year(1_000m, 1_120m, 870m, 1_210m, 900m, 1_060m, 780m, 980m, 1_230m, 860m, 1_100m, 940m, 950m),
                Year(1_000m, 930m, 1_220m, 850m, 1_080m, 1_160m, 810m, 1_240m, 900m, 1_040m, 790m, 1_090m, 890m),
                Year(1_000m, 1_180m, 840m, 1_090m, 870m, 950m, 1_250m, 820m, 1_130m, 910m, 1_200m, 860m, 900m),
                Year(1_000m, 860m, 1_200m, 910m, 1_150m, 840m, 1_060m, 980m, 1_210m, 830m, 1_100m, 890m, 970m))
            { CanBeCut = true },

            // Jump: 25% more, and it stayed
            new("Children", "School fees", LineType.Fixed, Account.ChequeA, "HILLTOP PRIMARY SCHOOL", 2,
                OnPlan(4_000m), OnPlan(4_000m), OnPlan(4_000m), OnPlan(4_000m), OnPlan(Every(4_000m).From(3, 5_000m))),

            // Quiet: Member B pays it from this year
            new("Children", "After-school care", LineType.Fixed, Account.ChequeA, "SUNNY AFTERCARE", 2,
                OnPlan(1_500m), OnPlan(1_500m), OnPlan(1_500m), OnPlan(1_500m), OnPlan(1_500m, Account.ChequeB)),

            // Quiet: new since August
            new("Children", "Swimming lessons", LineType.Variable, Account.ChequeB, "SPLASH SWIM SCHOOL", 7,
                new YearScript(Every(0m).From(8, 400m), Only((8, 400m), (9, 420m), (10, 410m), (11, 400m), (12, 400m)))),

            // Going well: better than plan
            new("Transport", "Fuel", LineType.Variable, Account.CardA, "HIGHWAY FUEL STOP", 5,
                new(Every(2_600m), Every(2_300m)), new(Every(2_600m), Every(2_300m)), new(Every(2_600m), Every(2_300m)), new(Every(2_600m), Every(2_300m)),
                Year(2_600m, 2_310m, 2_280m, 2_350m, 2_290m, 2_330m, 2_270m, 2_340m, 2_300m, 2_230m, 2_300m, 2_300m, 2_300m))
            { Payments = 2 },

            // Quiet: exactly inflation
            new("Transport", "Car insurance", LineType.Fixed, Account.ChequeA, "SAFEDRIVE INSURANCE", 1,
                OnPlan(1_200m), OnPlan(1_200m), OnPlan(1_200m), OnPlan(1_200m), OnPlan(1_254m)),

            // Quiet: planned this year, and not recorded
            new("Transport", "Car licence", LineType.Event, Account.CardA, "LICENCE OFFICE", 20,
                OnPlan(Only((5, 800m))), OnPlan(Only((5, 800m))), OnPlan(Only((5, 800m))), OnPlan(Only((5, 800m))),
                new YearScript(Only((5, 800m)), Only())),

            // Can't be cut, but hurts: three months, in no pattern. Quiet: a large payment in a month without a statement
            new("Health", "Medical costs", LineType.Variable, Account.CardA, "FAMILY PRACTICE", 11,
                OnPlan(600m), new(Every(600m), Every(600m).But((5, 9_000m))), OnPlan(600m), OnPlan(600m),
                new(Every(600m), Every(600m).But((2, 2_500m), (5, 2_000m), (8, 2_900m)))),

            // Plan and habit differ: planned in 2 months, bought in 8
            new("Personal", "Clothes", LineType.Event, Account.ChequeB, "THREADS CLOTHING", 21,
                OnPlan(Only((3, 1_500m), (9, 1_500m))), OnPlan(Only((3, 1_500m), (9, 1_500m))),
                OnPlan(Only((3, 1_500m), (9, 1_500m))), OnPlan(Only((3, 1_500m), (9, 1_500m))),
                new YearScript(
                    Only((3, 1_500m), (9, 1_500m)),
                    Only((1, 640m), (2, 580m), (3, 1_450m), (4, 720m), (5, 690m), (7, 610m), (8, 750m), (9, 1_380m)))),

            // Climbing: up by R3 twice in a row
            new("Personal", "Streaming", LineType.Fixed, Account.CardA, "STREAMBOX", 8,
                OnPlan(99m), OnPlan(99m), OnPlan(99m), OnPlan(Every(99m).From(3, 102m)), OnPlan(Every(102m).From(3, 105m))),

            // Quiet: one expensive month
            new("Personal", "Gifts", LineType.Variable, Account.ChequeB, "GIFT GALLERY", 14,
                OnPlan(500m), OnPlan(500m), OnPlan(500m), OnPlan(500m), new(Every(500m), Every(500m).But((4, 2_500m))))
            { CanBeCut = true }
        ],

        // No line for it: 3 of the last 4 months
        Unsorted: new("Trips", "N1 TOLL PLAZA", Account.CardA, 22, Only((6, 1_170m), (7, 1_215m), (9, 1_128m))),
        Missing: new(3, 5, Account.CardA),
        Inflation: [5.2m, 4.4m, 3.9m, 4.2m, 4.5m],
        Expected:
        [
            new(ThisYear, InsightKind.AboveInflation, "Internet", 140m, HouseholdBuilder.MemberA),
            new(ThisYear, InsightKind.AboveInflation, "Groceries", 10_098m, HouseholdBuilder.MemberB),
            new(ThisYear, InsightKind.Climbing, "Streaming", 27m, HouseholdBuilder.MemberA),
            new(ThisYear, InsightKind.Climbing, "Take-aways", 1_620m, HouseholdBuilder.MemberB),
            new(ThisYear, InsightKind.Jump, "School fees", 7_000m, HouseholdBuilder.MemberA),
            new(ThisYear, InsightKind.EveryYearAgain, "Electricity", 2_100m),
            new(ThisYear, InsightKind.PlanIsAlwaysWrong, "House maintenance", 6_750m),
            new(ThisYear, InsightKind.NoLineForIt, "N1 TOLL PLAZA", 3_513m),
            new(ThisYear, InsightKind.CostsOutgrowIncome, ExpectedInsight.AllCosts, 3_159m),
            new(ThisYear, InsightKind.CannotBeCutButHurts, "Medical costs", 5_600m),
            new(ThisYear, InsightKind.PlanAndHabitDiffer, "Clothes", 3_990m),
            new(ThisYear, InsightKind.IncomeBelowPlan, "Salary, Member B", 7_935m, HouseholdBuilder.MemberB),
            new(ThisYear, InsightKind.GoingWell, "Fuel", 2_700m),
            new(ThisYear, InsightKind.GoingWell, "Household goods", -40m),
            .. ExpectedInsight.OnPlan(ThisYear, "Salary, Member A", "Home loan", "Gas", "After-school care", "Car insurance"),

            new(LastYear, InsightKind.EveryYearAgain, "Electricity", 2_100m),
            new(LastYear, InsightKind.PlanIsAlwaysWrong, "House maintenance", 6_750m),
            new(LastYear, InsightKind.GoingWell, "Fuel", 3_600m),
            .. ExpectedInsight.OnPlan(
                LastYear, "Salary, Member A", "Salary, Member B", "Home loan", "Gas", "Internet", "Groceries", "Take-aways", "Household goods",
                "School fees", "After-school care", "Car insurance", "Medical costs", "Streaming", "Gifts"),

            // The first high winter: three months over plan, and nothing yet to say that they come back
            new(2, InsightKind.CannotBeCutButHurts, "Electricity", 1_575m),
            new(2, InsightKind.GoingWell, "Fuel", 3_600m),
            .. ExpectedInsight.OnPlan(
                2, "Salary, Member A", "Salary, Member B", "Home loan", "Gas", "Internet", "Groceries", "Take-aways",
                "Household goods", "School fees", "After-school care", "Car insurance", "Medical costs", "Streaming", "Gifts"),

            // Without May, which no statement covers
            new(3, InsightKind.GoingWell, "Fuel", 3_300m),
            new(3, InsightKind.GoingWell, "Household goods", 60m),
            .. ExpectedInsight.OnPlan(
                3, "Salary, Member A", "Salary, Member B", "Home loan", "Electricity", "Gas", "Internet", "House maintenance", "Groceries",
                "Take-aways", "School fees", "After-school care", "Car insurance", "Medical costs", "Streaming", "Gifts"),

            new(4, InsightKind.GoingWell, "Fuel", 3_600m),
            .. ExpectedInsight.OnPlan(
                4, "Salary, Member A", "Salary, Member B", "Home loan", "Electricity", "Gas", "Internet", "House maintenance", "Groceries",
                "Take-aways", "Household goods", "School fees", "After-school care", "Car insurance", "Medical costs", "Streaming", "Gifts")
        ],
        Quiet:
        [
            new(QuietScenario.OneExpensiveMonth, ThisYear, "Gifts"),
            new(QuietScenario.PlannedSeason, ThisYear, "Gas"),
            new(QuietScenario.OnlySwings, ThisYear, "Household goods"),
            new(QuietScenario.ExactlyInflation, ThisYear, "Car insurance"),
            new(QuietScenario.AnotherMemberPays, ThisYear, "After-school care"),
            new(QuietScenario.NewLine, ThisYear, "Swimming lessons"),
            new(QuietScenario.UncoveredMonth, 3, "Medical costs"),
            new(QuietScenario.PlannedNotRecorded, ThisYear, "Car licence")
        ]);
}

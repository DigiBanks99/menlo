using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Insights;
using static Menlo.DemoHousehold.Amounts;

namespace Menlo.DemoHousehold;

/// <summary>
/// The household that is kept apart from tuning, to test the result with. It has every scenario too, with other names,
/// amounts and months. Every name and amount is made up.
/// </summary>
internal static class KeptApartHousehold
{
    private const int LastYear = 1;
    private const int ThisYear = 0;

    private static readonly int[] ColdMonths = [5, 6, 7];
    private static readonly decimal[] HighSummer = Every(900m).But((1, 1_260m), (2, 1_260m), (12, 1_260m));

    public static HouseholdScript Script { get; } = new(
        Lines:
        [
            // Income below plan: three months in a row
            new("Income", "Commission, Member A", LineType.Fixed, Account.ChequeA, "NORTHERN PROPERTY COMMISSION", 27,
                OnPlan(22_000m), OnPlan(23_000m), OnPlan(24_000m), OnPlan(25_000m),
                new(Every(26_000m), Every(26_000m).But((4, 23_900m), (5, 23_900m), (6, 23_900m))))
            { IsIncome = true },

            new("Income", "Pay, Member B", LineType.Fixed, Account.ChequeB, "RIVERSIDE CLINIC PAYROLL", 25,
                OnPlan(15_200m), OnPlan(15_900m), OnPlan(16_700m), OnPlan(17_500m), OnPlan(19_300m))
            { IsIncome = true },

            // Going well
            new("House", "Bond repayment", LineType.Fixed, Account.ChequeA, "BOND REPAYMENT", 1,
                OnPlan(9_800m), OnPlan(9_800m), OnPlan(9_800m), OnPlan(9_800m), OnPlan(9_800m)),

            // Every year again: 40% higher in summer, with the same amount planned every month
            new("House", "Water", LineType.Variable, Account.ChequeB, "MUNICIPAL WATER", 10,
                OnPlan(900m), OnPlan(900m), Year(990m, HighSummer), Year(990m, HighSummer), Year(990m, HighSummer)),

            // Quiet: higher when it is cold, as planned
            new("House", "Firewood", LineType.Variable, Account.ChequeA, "BRAAI WOOD YARD", 12,
                [.. Enumerable.Repeat(OnPlan(Every(150m).But((5, 650m), (6, 650m), (7, 650m))), 5)])
            { Season = new(ColdMonths, 500m) },

            // Above inflation. R50 more is within the on-plan band, so it is no jump
            new("House", "Cellphone contract", LineType.Fixed, Account.CardA, "MOBILE CONTRACT", 4,
                OnPlan(640m), OnPlan(640m), OnPlan(640m), OnPlan(640m), OnPlan(Every(640m).From(2, 690m))),

            // Quiet: exactly inflation
            new("House", "Home insurance", LineType.Fixed, Account.ChequeA, "ROOFTOP INSURANCE", 1,
                OnPlan(950m), OnPlan(950m), OnPlan(950m), OnPlan(950m), OnPlan(988m)),

            // Above inflation: 15% over the year, in no order
            new("Eating", "Food shop", LineType.Variable, Account.CardA, "VALLEY SUPERMARKET", 3,
                OnPlan(5_100m), OnPlan(5_200m), OnPlan(5_300m), OnPlan(5_400m),
                Year(6_200m, 6_100m, 6_350m, 6_200m, 6_050m, 6_400m, 6_150m, 6_250m, 6_300m, 6_090m, 6_200m, 6_200m, 6_200m))
            { Payments = 4 },

            // Climbing: a little more nearly every month
            new("Eating", "Coffee and lunches", LineType.Variable, Account.CardA, "BEAN AND CRUST CAFE", 17,
                OnPlan(700m), OnPlan(700m), OnPlan(700m), OnPlan(700m),
                Year(750m, 705m, 740m, 730m, 780m, 800m, 835m, 850m, 880m, 905m, 930m, 950m, 980m))
            { CanBeCut = true },

            // Jump: 25% more, and it stayed
            new("Wellbeing", "Medical aid", LineType.Fixed, Account.ChequeB, "CAREFIRST MEDICAL AID", 1,
                OnPlan(3_200m), OnPlan(3_200m), OnPlan(3_200m), OnPlan(3_200m), OnPlan(Every(3_200m).From(4, 4_000m))),

            // Can't be cut, but hurts: three months, in no pattern. Quiet: a large payment in a month without a statement
            new("Wellbeing", "Dentist and pharmacy", LineType.Variable, Account.ChequeB, "MAIN ROAD PHARMACY", 19,
                OnPlan(450m), new(Every(450m), Every(450m).But((10, 7_500m))), OnPlan(450m), OnPlan(450m),
                new(Every(450m), Every(450m).But((1, 1_550m), (4, 2_100m), (7, 1_350m)))),

            // Quiet: one expensive month
            new("Wellbeing", "Haircuts", LineType.Variable, Account.ChequeB, "SCISSORS SALON", 15,
                OnPlan(350m), OnPlan(350m), OnPlan(350m), OnPlan(350m), new(Every(350m), Every(350m).But((6, 1_900m))))
            { CanBeCut = true },

            // Quiet: Member A pays it from this year
            new("Children", "Nursery school", LineType.Fixed, Account.ChequeB, "LITTLE STEPS NURSERY", 2,
                OnPlan(2_100m), OnPlan(2_100m), OnPlan(2_100m), OnPlan(2_100m), OnPlan(2_100m, Account.ChequeA)),

            // Quiet: new since August
            new("Children", "Karate", LineType.Variable, Account.ChequeA, "DRAGON KARATE CLUB", 7,
                new YearScript(Every(0m).From(8, 350m), Only((8, 350m), (9, 350m), (10, 350m), (11, 350m), (12, 350m)))),

            // Quiet: only swings
            new("Pets", "Pet food and vet", LineType.Variable, Account.ChequeA, "PAWS PET SUPPLIES", 9,
                Year(800m, 720m, 890m, 760m, 960m, 650m, 830m, 910m, 700m, 840m, 740m, 930m, 670m),
                Year(800m, 900m, 690m, 970m, 730m, 850m, 640m, 780m, 980m, 700m, 870m, 760m, 730m),
                Year(800m, 750m, 980m, 690m, 860m, 930m, 660m, 990m, 720m, 830m, 640m, 870m, 680m),
                Year(800m, 940m, 680m, 870m, 700m, 760m, 1_000m, 650m, 900m, 700m, 960m, 690m, 750m),
                Year(800m, 690m, 960m, 730m, 920m, 670m, 850m, 780m, 970m, 630m, 880m, 710m, 810m))
            { CanBeCut = true },

            // Going well: better than plan
            new("Getting around", "Petrol", LineType.Variable, Account.CardA, "QUICKFILL PETROL", 6,
                new(Every(1_900m), Every(1_650m)), new(Every(1_900m), Every(1_650m)), new(Every(1_900m), Every(1_650m)),
                new(Every(1_900m), Every(1_650m)), new(Every(1_900m), Every(1_650m)))
            { Payments = 2 },

            // Plan is always wrong: two complete years
            new("Getting around", "Car repairs", LineType.Provision, Account.ChequeA, "MOTOR WORKSHOP", 23,
                new(Every(800m), Only((2, 5_200m), (9, 4_400m))),
                new(Every(800m), Only((4, 3_800m), (8, 5_000m))),
                new(Every(800m), Only((3, 6_000m), (7, 4_900m), (10, 2_500m))),
                new(Every(800m), Only((3, 1_950m), (5, 3_900m), (10, 8_300m))),
                new(Every(800m), Only((4, 2_600m), (7, 3_900m)))),

            // Plan and habit differ: planned in 2 months, bought in 7
            new("Leisure", "Garden", LineType.Event, Account.ChequeA, "GREEN FINGERS NURSERY", 20,
                OnPlan(Only((4, 900m), (8, 900m))), OnPlan(Only((4, 900m), (8, 900m))),
                OnPlan(Only((4, 900m), (8, 900m))), OnPlan(Only((4, 900m), (8, 900m))),
                new YearScript(
                    Only((4, 900m), (8, 900m)),
                    Only((1, 310m), (2, 280m), (3, 350m), (4, 880m), (6, 300m), (7, 260m), (8, 910m)))),

            // Climbing: up by R4 twice in a row
            new("Leisure", "Music app", LineType.Fixed, Account.ChequeB, "TUNEWAVE MUSIC", 8,
                OnPlan(119m), OnPlan(119m), OnPlan(119m), OnPlan(Every(119m).From(8, 123m)), OnPlan(Every(123m).From(6, 127m))),

            // Quiet: planned this year, and not recorded
            new("Leisure", "TV licence", LineType.Event, Account.ChequeB, "TELEVISION LICENCE", 24,
                OnPlan(Only((3, 265m))), OnPlan(Only((3, 265m))), OnPlan(Only((3, 265m))), OnPlan(Only((3, 265m))),
                new YearScript(Only((3, 265m)), Only()))
        ],

        // No line for it: 3 of the last 4 months
        Unsorted: new("Outings", "CITY PARKADE", Account.ChequeB, 26, Only((6, 460m), (8, 515m), (9, 490m))),
        Missing: new(3, 10, Account.ChequeB),
        Inflation: [5.0m, 4.3m, 3.8m, 4.1m, 4.0m],
        Expected:
        [
            new(ThisYear, InsightKind.AboveInflation, "Cellphone contract", 400m, HouseholdBuilder.MemberA),
            new(ThisYear, InsightKind.AboveInflation, "Food shop", 7_290m, HouseholdBuilder.MemberA),
            new(ThisYear, InsightKind.Climbing, "Music app", 44m, HouseholdBuilder.MemberB),
            new(ThisYear, InsightKind.Climbing, "Coffee and lunches", 925m, HouseholdBuilder.MemberA),
            new(ThisYear, InsightKind.Jump, "Medical aid", 4_800m, HouseholdBuilder.MemberB),
            new(ThisYear, InsightKind.EveryYearAgain, "Water", 1_080m),
            new(ThisYear, InsightKind.PlanIsAlwaysWrong, "Car repairs", 4_550m),
            new(ThisYear, InsightKind.NoLineForIt, "CITY PARKADE", 1_465m),
            new(ThisYear, InsightKind.CostsOutgrowIncome, ExpectedInsight.AllCosts, 4_141m),
            new(ThisYear, InsightKind.CannotBeCutButHurts, "Dentist and pharmacy", 3_650m),
            new(ThisYear, InsightKind.PlanAndHabitDiffer, "Garden", 1_500m),
            new(ThisYear, InsightKind.IncomeBelowPlan, "Commission, Member A", 6_300m, HouseholdBuilder.MemberA),
            new(ThisYear, InsightKind.GoingWell, "Petrol", 2_250m),
            .. ExpectedInsight.OnPlan(
                ThisYear, "Pay, Member B", "Bond repayment", "Firewood", "Home insurance", "Nursery school", "Pet food and vet"),

            new(LastYear, InsightKind.EveryYearAgain, "Water", 1_080m),
            new(LastYear, InsightKind.PlanIsAlwaysWrong, "Car repairs", 4_550m),
            new(LastYear, InsightKind.GoingWell, "Petrol", 3_000m),
            .. ExpectedInsight.OnPlan(
                LastYear, "Commission, Member A", "Pay, Member B", "Bond repayment", "Firewood", "Cellphone contract", "Home insurance",
                "Food shop", "Coffee and lunches", "Medical aid", "Dentist and pharmacy", "Haircuts", "Nursery school", "Pet food and vet",
                "Music app"),

            // The first high summer: three months over plan, and nothing yet to say that they come back
            new(2, InsightKind.CannotBeCutButHurts, "Water", 810m),
            new(2, InsightKind.GoingWell, "Petrol", 3_000m),
            .. ExpectedInsight.OnPlan(
                2, "Commission, Member A", "Pay, Member B", "Bond repayment", "Firewood", "Cellphone contract", "Home insurance",
                "Food shop", "Coffee and lunches", "Medical aid", "Dentist and pharmacy", "Haircuts", "Nursery school", "Pet food and vet",
                "Music app"),

            // Without October, which no statement covers
            new(3, InsightKind.GoingWell, "Petrol", 2_750m),
            new(3, InsightKind.GoingWell, "Pet food and vet", 70m),
            .. ExpectedInsight.OnPlan(
                3, "Commission, Member A", "Pay, Member B", "Bond repayment", "Water", "Firewood", "Cellphone contract", "Home insurance",
                "Food shop", "Coffee and lunches", "Medical aid", "Dentist and pharmacy", "Haircuts", "Nursery school", "Car repairs",
                "Music app"),

            new(4, InsightKind.GoingWell, "Petrol", 3_000m),
            .. ExpectedInsight.OnPlan(
                4, "Commission, Member A", "Pay, Member B", "Bond repayment", "Water", "Firewood", "Cellphone contract", "Home insurance",
                "Food shop", "Coffee and lunches", "Medical aid", "Dentist and pharmacy", "Haircuts", "Nursery school", "Pet food and vet",
                "Car repairs", "Music app")
        ],
        Quiet:
        [
            new(QuietScenario.OneExpensiveMonth, ThisYear, "Haircuts"),
            new(QuietScenario.PlannedSeason, ThisYear, "Firewood"),
            new(QuietScenario.OnlySwings, ThisYear, "Pet food and vet"),
            new(QuietScenario.ExactlyInflation, ThisYear, "Home insurance"),
            new(QuietScenario.AnotherMemberPays, ThisYear, "Nursery school"),
            new(QuietScenario.NewLine, ThisYear, "Karate"),
            new(QuietScenario.UncoveredMonth, 3, "Dentist and pharmacy"),
            new(QuietScenario.PlannedNotRecorded, ThisYear, "TV licence")
        ]);
}

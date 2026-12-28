using Menlo.Ui.Components;

namespace Menlo.Api.Ui.Home.Prototype;

// PROTOTYPE (#1169): made-up data. "Today" is 15 July 2026.

/// <summary>The page's state in the URL: the variant, whose Net, and which made-up situation.</summary>
public sealed record ProtoHomeQuery(string Variant, string View, string State)
{
    public const string Path = "/home/prototype";

    public static readonly (string Key, string Name)[] Variants = [("A", "Answer first"), ("B", "Side by side"), ("C", "Counts board")];
    public static readonly (string Key, string Name)[] Views = [("household", "Household"), ("a", "Member A"), ("b", "Member B")];
    public static readonly (string Key, string Name)[] States = [("over", "Over plan"), ("ok", "On plan"), ("clear", "Nothing to do"), ("none", "No budget")];

    public static ProtoHomeQuery From(string? variant, string? view, string? state) =>
        new(Known(Variants, variant), Known(Views, view), Known(States, state));

    public string VariantName => Variants.First(v => v.Key == Variant).Name;
    public string ViewName => Views.First(v => v.Key == View).Name;

    public string Url(string? variant = null, string? view = null, string? state = null) =>
        $"{Path}?variant={variant ?? Variant}&view={view ?? View}&state={state ?? State}";

    public string Step(int by)
    {
        int index = Array.FindIndex(Variants, v => v.Key == Variant);
        return Url(variant: Variants[(index + by + Variants.Length) % Variants.Length].Key);
    }

    private static string Known((string Key, string Name)[] options, string? value) =>
        options.Any(o => o.Key == value) ? value! : options[0].Key;
}

/// <summary>Expected Net against planned Net for the chosen view, with what moved it.</summary>
public sealed record ProtoNet(
    string Short,
    string Sentence,
    string Expected,
    string Planned,
    string Difference,
    string Judgement,
    MnlTone Tone,
    decimal ExpectedPercent,
    decimal PlannedPercent,
    IReadOnlyList<ProtoReason> Reasons);

/// <summary>A line that moved the Net.</summary>
public sealed record ProtoReason(string Line, string Detail, string Effect);

/// <summary>A thing that needs attention.</summary>
public sealed record ProtoItem(string Title, string Detail, string Go, IReadOnlyList<string> Actions, int Count = 1);

/// <summary>The items of one kind.</summary>
public sealed record ProtoKind(string Name, string Quiet, MnlIconName Icon, MnlTone Tone, IReadOnlyList<ProtoItem> Items)
{
    public int Count => Items.Sum(item => item.Count);
}

/// <summary>The prototype's view model.</summary>
public sealed record ProtoHome(ProtoHomeQuery Query, string Month, string DaysLeft, ProtoNet? Net, IReadOnlyList<ProtoKind> Kinds)
{
    public int Count => Kinds.Sum(kind => kind.Items.Count);

    public string CountText => Count switch
    {
        0 => "Nothing needs your attention",
        1 => "1 thing needs your attention",
        _ => $"{Count} things need your attention"
    };

    public IReadOnlyList<MnlSegment> ViewSegments =>
        [.. ProtoHomeQuery.Views.Select(v => new MnlSegment(v.Key, v.Name, Query.Url(view: v.Key)))];

    public static ProtoHome Build(ProtoHomeQuery query) => new(
        query,
        "July 2026",
        "16 days left",
        query.State == "none" ? null : NetOf(query),
        KindsOf(query.State));

    private static ProtoNet NetOf(ProtoHomeQuery query)
    {
        // Fuel (+R600) is Member A's line. Electricity (+R100) is shared equally.
        bool over = query.State == "over";
        (int planned, int fuel, int electricity) = query.View switch
        {
            "a" => (3200, 600, 50),
            "b" => (1800, 0, 50),
            _ => (5000, 600, 100)
        };

        int less = electricity + (over ? fuel : 0);
        int expected = planned - less;

        // The budget page's bands: within 5% or R50 is on plan; more than 20% and at least R500 is well worse
        bool onPlan = less <= Math.Max(planned * 0.05m, 50m);
        bool wellWorse = less > planned * 0.20m && less >= 500;

        List<ProtoReason> reasons = [];
        if (over && fuel > 0)
        {
            reasons.Add(new("Fuel", "R 3 600 paid of R 3 000", $"−{Rand(fuel)}"));
        }

        reasons.Add(new("Electricity", query.View == "household" ? "R 2 480 paid of R 2 380" : "Half of R 2 480 paid of R 2 380", $"−{Rand(electricity)}"));

        return new ProtoNet(
            onPlan ? "Yes, on plan." : wellWorse ? "No, well off plan." : "Not quite.",
            onPlan
                ? $"July should end with {Rand(expected)} left, as planned."
                : $"July should end with {Rand(expected)} left. That is {Rand(less)} less than planned.",
            Rand(expected),
            Rand(planned),
            $"{Rand(less)} less than planned",
            onPlan ? "On plan" : wellWorse ? "Well worse than plan" : "Worse than plan",
            onPlan ? MnlTone.Success : wellWorse ? MnlTone.Error : MnlTone.Warning,
            expected * 100m / 5000m,
            planned * 100m / 5000m,
            reasons);
    }

    private static List<ProtoKind> KindsOf(string state)
    {
        bool over = state == "over";
        bool some = over || state == "ok";

        return
        [
            new("To check", "No receipts or statements waiting", MnlIconName.Receipt, MnlTone.Info,
            [
                .. When(some, new ProtoItem("2 receipts to check", "The newest was added today", "/receipts", ["Check"], 2)),
                .. When(over, new ProtoItem("1 statement to finish", "6 rows left to decide", "/statements", ["Finish"]))
            ]),
            new("Suggestions", "No suggestions from the agent", MnlIconName.Lightbulb, MnlTone.Accent,
            [
                .. When(over, new ProtoItem("Plan R 3 400 for fuel", "Fuel went over its allowance 3 months in a row", "/budgets", ["Commit", "Dismiss"]))
            ]),
            new("Off plan", "Every line is on plan", MnlIconName.TrendingUp, MnlTone.Warning,
            [
                .. When(over, new ProtoItem("Electricity is over", "R 450 over, last 3 months", "/budgets", ["Open line"]))
            ]),
            new("Not found", "Every planned payment was found", MnlIconName.Search, MnlTone.Warning,
            [
                .. When(some, new ProtoItem("Internet wasn't on the statements", "R 900 planned in June", "/statements", ["Record payment", "Nothing this month"]))
            ]),
            new("Did it happen?", "No events waiting for an answer", MnlIconName.Calendar, MnlTone.Info,
            [
                .. When(over, new ProtoItem("Did \"Tenant moves in\" happen?", "Expected in June", "/budgets", ["It happened", "Move the date"]))
            ])
        ];
    }

    private static ProtoItem[] When(bool show, ProtoItem item) => show ? [item] : [];

    private static string Rand(int amount) => amount >= 1000 ? $"R {amount / 1000} {amount % 1000:000}" : $"R {amount}";
}

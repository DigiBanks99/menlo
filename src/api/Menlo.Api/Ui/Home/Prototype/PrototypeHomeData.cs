using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Home.Prototype;

// PROTOTYPE (#1169), round 2: made-up data. "Today" is 15 July 2026.

/// <summary>The page's state in the URL: the variant, whose Net, which made-up situation, and variant F's open item.</summary>
public sealed record ProtoHomeQuery(string Variant, string View, string State, int Item, bool All)
{
    public const string Path = "/home/prototype";

    public static readonly (string Key, string Name)[] Variants = [("G", "Dropdown, one at a time, see all")];
    public static readonly (string Key, string Name)[] Views = [("household", "Household"), ("a", "Member A"), ("b", "Member B")];
    public static readonly (string Key, string Name)[] States = [("over", "Over plan"), ("ok", "On plan"), ("clear", "Nothing to do"), ("none", "No budget")];

    public static ProtoHomeQuery From(string? variant, string? view, string? state, int item, bool all) =>
        new(Known(Variants, variant), Known(Views, view), Known(States, state), item, all);

    public string VariantName => Variants.First(v => v.Key == Variant).Name;

    public string Url(string? variant = null, string? view = null, string? state = null, int? item = null, bool? all = null) =>
        $"{Path}?variant={variant ?? Variant}&view={view ?? View}&state={state ?? State}&item={item ?? Item}&all={((all ?? All) ? "true" : "false")}";

    public string Step(int by)
    {
        int index = Array.FindIndex(Variants, v => v.Key == Variant);
        return Url(variant: Variants[(index + by + Variants.Length) % Variants.Length].Key);
    }

    private static string Known((string Key, string Name)[] options, string? value) =>
        options.Any(o => o.Key == value) ? value! : options[0].Key;
}

/// <summary>One choice of the picker, with how that view is doing.</summary>
public sealed record ProtoWho(string Name, string Initials, string Url, bool Selected, ProtoNet Net);

/// <summary>Expected Net against planned Net for a view, with what moved it.</summary>
public sealed record ProtoNet(
    string Answer,
    string Judgement,
    string Tone,
    string Expected,
    string Planned,
    string Difference,
    string ExpectedWidth,
    IReadOnlyList<ProtoReason> Reasons);

/// <summary>A line that moved the Net, and where its piece of the bar is, in hundredths of the planned Net.</summary>
public sealed record ProtoReason(string Line, string Effect, string Start, string Width);

/// <summary>How much it matters when an item is ignored: "problem", "soon" or "nice".</summary>
public sealed record ProtoItem(string Level, MnlIconName Icon, string Title, string Consequence, string Action, string? Other);

/// <summary>The prototype's view model.</summary>
public sealed record ProtoHome(ProtoHomeQuery Query, bool HasBudget, IReadOnlyList<ProtoWho> Who, IReadOnlyList<ProtoItem> Items)
{
    public IReadOnlyList<MnlOption> ViewOptions => [.. ProtoHomeQuery.Views.Select(v => new MnlOption(v.Key, v.Name))];

    public ProtoNet Net => Who.First(w => w.Selected).Net;

    public IReadOnlyList<ProtoItem> Problems => [.. Items.Where(i => i.Level == "problem")];
    public IReadOnlyList<ProtoItem> Soon => [.. Items.Where(i => i.Level == "soon")];
    public IReadOnlyList<ProtoItem> Nice => [.. Items.Where(i => i.Level == "nice")];

    public string Headline => (Problems.Count, Soon.Count, Nice.Count) switch
    {
        (0, 0, 0) => "Nothing needs your attention",
        (0, 0, _) => "Nothing urgent",
        (0, _, _) => "No problems, a few things to do soon",
        (1, _, _) => "1 problem to deal with",
        _ => $"{Problems.Count} problems to deal with"
    };

    /// <summary>Variant F's open item, from 1.</summary>
    public int Current => Math.Clamp(Query.Item, 1, Math.Max(1, Items.Count));

    public static string LevelName(string level) => level switch
    {
        "problem" => "Problem",
        "soon" => "Do soon",
        _ => "When you have time"
    };

    public static ProtoHome Build(ProtoHomeQuery query) => new(
        query,
        query.State != "none",
        [
            .. ProtoHomeQuery.Views.Select(v => new ProtoWho(
                v.Name,
                v.Key == "household" ? "All" : v.Key.ToUpperInvariant(),
                query.Url(view: v.Key),
                v.Key == query.View,
                NetOf(v.Key, query.State == "over")))
        ],
        ItemsOf(query.State));

    private static ProtoNet NetOf(string view, bool over)
    {
        // Fuel (R600 over) is Member A's line. Electricity (R100 over) is shared equally.
        (int planned, int fuel, int electricity) = view switch
        {
            "a" => (3200, 600, 50),
            "b" => (1800, 0, 50),
            _ => (5000, 600, 100)
        };
        fuel = over ? fuel : 0;

        int less = fuel + electricity;
        int expected = planned - less;

        // The budget page's bands: within 5% or R50 is on plan; more than 20% and at least R500 is well worse
        bool onPlan = less <= Math.Max(planned * 0.05m, 50m);
        bool wellWorse = less > planned * 0.20m && less >= 500;

        string Part(int amount) => (amount * 100m / planned).ToString("0.##", CultureInfo.InvariantCulture);

        List<ProtoReason> reasons = [];
        if (fuel > 0)
        {
            reasons.Add(new("Fuel", $"−{Rand(fuel)}", Part(expected), Part(fuel)));
        }

        reasons.Add(new("Electricity", $"−{Rand(electricity)}", Part(expected + fuel), Part(electricity)));

        return new ProtoNet(
            onPlan ? "Yes, on plan" : wellWorse ? "No, well off plan" : "Not quite",
            onPlan ? "On plan" : wellWorse ? "Well worse than plan" : "Worse than plan",
            onPlan ? "success" : wellWorse ? "error" : "warning",
            Rand(expected),
            Rand(planned),
            $"{Rand(less)} less than planned",
            Part(expected),
            reasons);
    }

    private static List<ProtoItem> ItemsOf(string state)
    {
        List<ProtoItem> items = [];
        if (state == "over")
        {
            items.Add(new("problem", MnlIconName.Search, "Internet wasn't on June's statements", "It may not be paid. R 900 was planned.", "Record payment", "Nothing this month"));
            items.Add(new("problem", MnlIconName.TrendingUp, "Fuel is over for the third month", "At this rate every month ends about R 600 short. The agent suggests planning R 3 400.", "See suggestion", "Dismiss"));
            items.Add(new("soon", MnlIconName.Calendar, "Did \"Tenant moves in\" happen in June?", "The plan already counts the rent.", "It happened", "Move the date"));
        }

        if (state is "over" or "ok")
        {
            items.Add(new("soon", MnlIconName.ListChecks, "Finish June's statement", "6 rows aren't in the figures yet.", "Finish", null));
            items.Add(new("nice", MnlIconName.Receipt, "2 receipts to check", "Their statement will bring them in too.", "Check", null));
            items.Add(new("nice", MnlIconName.Lightbulb, "Water could be planned R 100 lower", "Under plan 3 months in a row.", "See suggestion", "Dismiss"));
        }

        return items;
    }

    private static string Rand(int amount) => amount >= 1000 ? $"R {amount / 1000} {amount % 1000:000}" : $"R {amount}";
}

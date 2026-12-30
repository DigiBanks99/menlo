using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Insights;

/// <summary>
/// A part that a story is made of.
/// </summary>
/// <param name="Name">What it is.</param>
/// <param name="Amount">How much of the story it is, in rand.</param>
/// <param name="IsAMonth">Whether that is for a month: true for a part of a rise, false for the effect of one of its
/// findings.</param>
public sealed record StoryPart(string Name, decimal Amount, bool IsAMonth);

/// <summary>
/// Something the household could consider.
/// </summary>
/// <param name="Text">What it could do.</param>
/// <param name="SavesAYear">What that saves in a year in rand, or <see langword="null"/> when that isn't known.</param>
public sealed record StoryOption(string Text, decimal? SavesAYear = null);

/// <summary>
/// A story in simple sentences, which stand on their own.
/// </summary>
/// <param name="Title">The conclusion.</param>
/// <param name="Sentence">The figures behind it.</param>
/// <param name="Parts">What a rise is made of, or what each thing in a joined story adds, or none.</param>
/// <param name="Meaning">Who is behind it and what is known to cause it, or <see langword="null"/> when neither is known.</param>
/// <param name="Options">What to consider, or none.</param>
public sealed record StoryText(
    string Title,
    string Sentence,
    IReadOnlyList<StoryPart> Parts,
    string? Meaning,
    IReadOnlyList<StoryOption> Options)
{
    private const string WhatCanWait = "Looking at what can wait";
    private const string AHigherPlan = "Planning a higher amount";

    /// <summary>Gets the other findings of a joined story in sentences, or none.</summary>
    public IReadOnlyList<string> Others { get; init; } = [];

    private static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = "\u00a0", NumberDecimalSeparator = "." };

    /// <summary>
    /// Writes down a story. Its largest finding gives the title and the first sentence, and the others follow in
    /// sentences.
    /// </summary>
    /// <param name="findings">What was found, the largest effect first.</param>
    /// <param name="year">The calendar year it is for.</param>
    /// <param name="isOver">Whether that year is over.</param>
    /// <param name="members">The names of the members.</param>
    public static StoryText Of(IReadOnlyList<Finding> findings, int year, bool isOver, IReadOnlyDictionary<UserId, string> members)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(members);

        StoryText largest = Of(findings[0], year, isOver, members);
        List<StoryPart> shares = [.. findings.DistinctBy(finding => finding.About).Select(finding => new StoryPart(finding.About.Name, finding.Effect, IsAMonth: false))];

        return largest with
        {
            Parts = shares.Count > 1 ? shares : largest.Parts,
            Others =
            [
                .. findings.Skip(1)
                    .Select(finding => Of(finding, year, isOver, members))
                    .Select(text => string.Join(' ', new[] { $"{text.Title}.", text.Sentence, text.Meaning }.OfType<string>()))
            ]
        };
    }

    private static StoryText Of(Finding finding, int year, bool isOver, IReadOnlyDictionary<UserId, string> members)
    {
        string name = finding.About.Name;
        bool isPlural = IsPlural(name);

        return finding.Kind switch
        {
            InsightKind.AboveInflation => Rise(finding, members, $"{name} rose faster than inflation", AboveInflation(finding, isOver)),
            InsightKind.Climbing => Rise(
                finding,
                members,
                $"{name} {(isOver ? "kept" : isPlural ? "keep" : "keeps")} going up",
                $"{They(finding)} went from {Rand(finding, FactName.From)} a month in {Month(finding.FromMonth, year)} to {Rand(finding, FactName.To)} in {Month(finding.ToMonth, year)}."),
            InsightKind.Jump => Rise(
                finding,
                members,
                $"{name} went up and stayed up",
                $"{They(finding)} went from {Rand(finding, FactName.From)} to {Rand(finding, FactName.To)} in {Month(finding.ToMonth, year)}."),
            InsightKind.EveryYearAgain => Plain(
                $"{name} {(isPlural ? "are" : "is")} higher {Season(finding.HighMonths)}",
                $"{They(finding)} cost about {Rand(finding, FactName.ExtraAMonth)} a month more in {Months(finding.HighMonths)}, two years in a row. The plan doesn't expect it.",
                "Adding a seasonal variation to the plan"),
            InsightKind.PlanIsAlwaysWrong => Plain(
                $"{name} {(isPlural ? "cost" : "costs")} more than you plan, every year",
                $"{They(finding)} went over by {Rand(finding, FactName.OverTheYearBefore)} in {Text(finding.CompleteYear - 1)} and {Rand(finding, FactName.OverLastYear)} in {Text(finding.CompleteYear)}.",
                AHigherPlan,
                WhatCanWait),
            InsightKind.NoLineForIt => Plain(
                $"You {(isOver ? "kept" : "keep")} paying {name} without a line for it",
                $"{Rand(finding, FactName.Recorded)} {(isOver ? "that year" : "so far this year")}, in {Text(finding[FactName.MonthsPaid])} of the last {Text(finding[FactName.Months])} months.",
                "Giving it a line of its own",
                "Looking at whether you still need it"),
            InsightKind.CostsOutgrowIncome => Plain(
                $"Your costs {(isOver ? "grew" : "grow")} faster than your income",
                $"Costs went up {Percent(finding, FactName.CostsPercent)} and income {IncomeChange(finding[FactName.IncomePercent].GetValueOrDefault())}.",
                WhatCanWait,
                "Looking at whether each cost is still needed"),
            InsightKind.CannotBeCutButHurts => Plain(
                $"{name} {(isOver ? "kept" : isPlural ? "keep" : "keeps")} surprising you",
                $"{They(finding)} went over plan in {Text(finding[FactName.MonthsPaid])} of the last {Text(finding[FactName.Months])} months, at no fixed time.",
                AHigherPlan),
            InsightKind.PlanAndHabitDiffer => Plain(
                $"You {(isOver ? "paid" : "pay")} for {name} more often than you {(isOver ? "planned" : "plan")} for",
                Habit(finding),
                "Planning it every month",
                WhatCanWait),
            InsightKind.IncomeBelowPlan => Plain(
                $"{name}'s income {(isOver ? "was" : "is")} below plan",
                $"{Rand(finding, FactName.BelowAMonth)} a month less than planned, {Text(finding[FactName.Months])} months in a row.",
                WhatCanWait),
            InsightKind.GoingWell => GoingWell(finding, isOver),
            _ => throw new ArgumentOutOfRangeException(nameof(finding), finding.Kind, "There are no sentences for this kind.")
        };
    }

    private static StoryText Plain(string title, string sentence, params IEnumerable<string> options) =>
        new(title, sentence, [], Meaning: null, [.. options.Select(option => new StoryOption(option))]);

    private static string IncomeChange(decimal percent) => percent switch
    {
        0m => "stayed the same",
        < 0m => $"went down {Percent(-percent)}",
        _ => Percent(percent)
    };

    private static string Habit(Finding finding)
    {
        string them = IsPlural(finding.About.Name) ? "them" : "it";
        string paid = $"paid for {them} in {Text(finding[FactName.MonthsPaid])}";
        return finding[FactName.MonthsPlanned] switch
        {
            0m => $"You didn't plan {them}, and {paid} months.",
            1m => $"You planned {them} in 1 month and {paid}.",
            var planned => $"You planned {them} in {Text(planned)} months and {paid}."
        };
    }

    private static string AboveInflation(Finding finding, bool isOver)
    {
        string cost = isOver ? "cost" : IsPlural(finding.About.Name) ? "cost" : "costs";
        decimal more = finding[FactName.AMonthNow].GetValueOrDefault() - finding[FactName.AMonthBefore].GetValueOrDefault();
        return $"{They(finding)} {cost} {Rand(finding, FactName.AMonthNow)} a month, {Rand(more)} more than a year {(isOver ? "before" : "ago")}. "
            + $"That is {Percent(finding, FactName.RisePercent)}, and inflation was {Percent(finding, FactName.InflationPercent)}.";
    }

    private static StoryText Rise(Finding finding, IReadOnlyDictionary<UserId, string> members, string title, string sentence)
    {
        List<StoryPart> parts = [];
        if (finding[FactName.InflationAMonth] is { } inflation && finding[FactName.RestAMonth] is { } rest)
        {
            parts.AddRange(new StoryPart[] { new("Inflation", inflation, true), new("The rest", rest, true) }.Where(part => Math.Round(part.Amount) > 0m));
        }

        List<StoryOption> options = [];
        if (finding.Line?.Type == LineType.Fixed)
        {
            options.Add(new StoryOption("Finding out why, or looking for a better price"));
        }
        else if (finding[FactName.SavingAYear] is > 0m and var saving)
        {
            options.Add(new StoryOption("Going back to last year's level, at today's prices", saving));
        }

        options.Add(new StoryOption("Planning for it next year"));

        return new StoryText(title, sentence, parts, MeaningOf(finding, members), options);
    }

    private static string? MeaningOf(Finding finding, IReadOnlyDictionary<UserId, string> members)
    {
        List<string> sentences = [];
        if (finding.Member is { } behind && members.TryGetValue(behind, out string? name))
        {
            sentences.Add($"Most of the rise is in {name}'s payments.");
        }

        sentences.AddRange((finding.Line?.KnownRises ?? []).OrderBy(rise => rise.Month).Select(rise =>
        {
            string much = rise.Percent is { } percent ? Percent(percent) : Rand(rise.Amount.GetValueOrDefault());
            return rise.Trigger is { } trigger
                ? $"Its plan went up by {much} in {Month(rise.Month)}, because of \"{trigger}\"."
                : $"It has a yearly change of {much} in {Month(rise.Month)}.";
        }));

        return sentences.Count == 0 ? null : string.Join(' ', sentences);
    }

    private static StoryText GoingWell(Finding finding, bool isOver)
    {
        bool isBetter = finding.Band == VarianceBand.Better;
        bool isIncome = finding.Line?.Direction == LineDirection.Income;
        string be = isOver ? IsPlural(finding.About.Name) ? "were" : "was" : IsPlural(finding.About.Name) ? "are" : "is";
        string soFar = isOver ? "that year" : "so far";
        decimal months = finding[FactName.Months].GetValueOrDefault();
        decimal more = finding[FactName.Recorded].GetValueOrDefault() - finding[FactName.Planned].GetValueOrDefault();
        string did = isIncome ? "received" : "spent";

        string sentence = finding[FactName.MonthsAsPlanned] == months
            ? $"You {(isIncome ? "received" : "paid")} what you planned in all {months.ToString("0", CultureInfo.InvariantCulture)} months."
            : Math.Round(more, MidpointRounding.AwayFromZero) == 0m
                ? $"You {did} what you planned {soFar}."
                : $"You {did} {Rand(Math.Abs(more))} {(more > 0m ? "more" : "less")} than planned {soFar}{(isBetter ? "." : ", which is close to the plan.")}";

        return new StoryText($"{finding.About.Name} {be} {(isBetter ? "better than" : "on")} plan", sentence, [], Meaning: null, []);
    }

    private static string They(Finding finding) => IsPlural(finding.About.Name) ? "They" : "It";

    // A guess from the last letters of the name, before a comma: "School fees" and "Salary, Member A"
    private static bool IsPlural(string name)
    {
        string word = name.Split(',')[0].Trim().Split(' ')[^1];
        return word.Length > 3
            && word.EndsWith('s')
            && !word.EndsWith("ss", StringComparison.Ordinal)
            && !word.EndsWith("us", StringComparison.Ordinal)
            && !word.EndsWith("is", StringComparison.Ordinal);
    }

    // Winter is June to August here. Other months are named, or a year has too many of them for a name
    private static string Season(IReadOnlyList<int> months) => months switch
    {
        [var only] => $"every {Month(only)}",
        _ when months.All(month => month is >= 6 and <= 8) => "every winter",
        _ when months.All(month => month is 12 or <= 2) => "every summer",
        _ when months.All(month => month is >= 3 and <= 5) => "every autumn",
        _ when months.All(month => month is >= 9 and <= 11) => "every spring",
        _ => "in the same months every year"
    };

    // "June to August", or "December to February" across the end of the year
    private static string Months(IReadOnlyList<int> months)
    {
        List<(int First, int Last)> runs = [];
        foreach (int month in months)
        {
            if (runs.Count > 0 && runs[^1].Last == month - 1)
            {
                runs[^1] = (runs[^1].First, month);
            }
            else
            {
                runs.Add((month, month));
            }
        }

        if (runs is [(1, var last), .., (var first, PlanCalculator.MonthsInYear)] and { Count: > 1 })
        {
            runs = [.. runs[1..^1], (first, last)];
        }

        List<string> names = [.. runs.Select(run => run.First == run.Last ? Month(run.First) : $"{Month(run.First)} to {Month(run.Last)}")];
        return names.Count == 1 ? names[0] : $"{string.Join(", ", names[..^1])} and {names[^1]}";
    }

    private static string Text(decimal? number) => number.GetValueOrDefault().ToString("0", CultureInfo.InvariantCulture);

    private static string Month(DateOnly? month, int year) => month is { } date
        ? date.Year == year ? Month(date.Month) : $"{Month(date.Month)} {date.Year.ToString(CultureInfo.InvariantCulture)}"
        : throw new ArgumentNullException(nameof(month));

    private static string Month(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);

    private static string Rand(Finding finding, FactName name) => Rand(finding[name].GetValueOrDefault());

    private static string Rand(decimal amount) => "R\u00a0" + Math.Round(amount, MidpointRounding.AwayFromZero).ToString("N0", Numbers);

    private static string Percent(Finding finding, FactName name) => Percent(finding[name].GetValueOrDefault());

    private static string Percent(decimal percent) => $"{percent.ToString("0.#", CultureInfo.InvariantCulture)}%";
}

using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Insights;

/// <summary>
/// A part that a rise is made of.
/// </summary>
/// <param name="Name">What it is.</param>
/// <param name="AMonth">How much of the rise it is, in rand a month.</param>
public sealed record StoryPart(string Name, decimal AMonth);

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
/// <param name="Parts">What a rise is made of, or none.</param>
/// <param name="Meaning">Who is behind it and what is known to cause it, or <see langword="null"/> when neither is known.</param>
/// <param name="Options">What to consider, or none.</param>
public sealed record StoryText(
    string Title,
    string Sentence,
    IReadOnlyList<StoryPart> Parts,
    string? Meaning,
    IReadOnlyList<StoryOption> Options)
{
    private static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = "\u00a0", NumberDecimalSeparator = "." };

    /// <summary>
    /// Writes down a finding.
    /// </summary>
    /// <param name="finding">The finding.</param>
    /// <param name="year">The calendar year it is for.</param>
    /// <param name="isOver">Whether that year is over.</param>
    /// <param name="members">The names of the members.</param>
    public static StoryText Of(Finding finding, int year, bool isOver, IReadOnlyDictionary<UserId, string> members)
    {
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentNullException.ThrowIfNull(members);

        return finding.Kind switch
        {
            InsightKind.AboveInflation => Rise(finding, members, $"{finding.Line.Name} rose faster than inflation", AboveInflation(finding, isOver)),
            InsightKind.Climbing => Rise(
                finding,
                members,
                $"{finding.Line.Name} {(isOver ? "kept" : IsPlural(finding.Line.Name) ? "keep" : "keeps")} going up",
                $"{They(finding)} went from {Rand(finding, FactName.From)} a month in {Month(finding.FromMonth, year)} to {Rand(finding, FactName.To)} in {Month(finding.ToMonth, year)}."),
            InsightKind.Jump => Rise(
                finding,
                members,
                $"{finding.Line.Name} went up and stayed up",
                $"{They(finding)} went from {Rand(finding, FactName.From)} to {Rand(finding, FactName.To)} in {Month(finding.ToMonth, year)}."),
            InsightKind.GoingWell => GoingWell(finding, isOver),
            _ => throw new ArgumentOutOfRangeException(nameof(finding), finding.Kind, "There are no sentences for this kind.")
        };
    }

    private static string AboveInflation(Finding finding, bool isOver)
    {
        string cost = isOver ? "cost" : IsPlural(finding.Line.Name) ? "cost" : "costs";
        decimal more = finding[FactName.AMonthNow].GetValueOrDefault() - finding[FactName.AMonthBefore].GetValueOrDefault();
        return $"{They(finding)} {cost} {Rand(finding, FactName.AMonthNow)} a month, {Rand(more)} more than a year {(isOver ? "before" : "ago")}. "
            + $"That is {Percent(finding, FactName.RisePercent)}, and inflation was {Percent(finding, FactName.InflationPercent)}.";
    }

    private static StoryText Rise(Finding finding, IReadOnlyDictionary<UserId, string> members, string title, string sentence)
    {
        List<StoryPart> parts = [];
        if (finding[FactName.InflationAMonth] is { } inflation && finding[FactName.RestAMonth] is { } rest)
        {
            parts.AddRange(new StoryPart[] { new("Inflation", inflation), new("The rest", rest) }.Where(part => Math.Round(part.AMonth) > 0m));
        }

        List<StoryOption> options = [];
        if (finding.Line.Type == LineType.Fixed)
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

        sentences.AddRange(finding.Line.KnownRises.OrderBy(rise => rise.Month).Select(rise =>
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
        bool isIncome = finding.Line.Direction == LineDirection.Income;
        string be = isOver ? IsPlural(finding.Line.Name) ? "were" : "was" : IsPlural(finding.Line.Name) ? "are" : "is";
        string soFar = isOver ? "that year" : "so far";
        decimal months = finding[FactName.Months].GetValueOrDefault();
        decimal more = finding[FactName.Recorded].GetValueOrDefault() - finding[FactName.Planned].GetValueOrDefault();
        string did = isIncome ? "received" : "spent";

        string sentence = finding[FactName.MonthsAsPlanned] == months
            ? $"You {(isIncome ? "received" : "paid")} what you planned in all {months.ToString("0", CultureInfo.InvariantCulture)} months."
            : Math.Round(more, MidpointRounding.AwayFromZero) == 0m
                ? $"You {did} what you planned {soFar}."
                : $"You {did} {Rand(Math.Abs(more))} {(more > 0m ? "more" : "less")} than planned {soFar}{(isBetter ? "." : ", which is close to the plan.")}";

        return new StoryText($"{finding.Line.Name} {be} {(isBetter ? "better than" : "on")} plan", sentence, [], Meaning: null, []);
    }

    private static string They(Finding finding) => IsPlural(finding.Line.Name) ? "They" : "It";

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

    private static string Month(DateOnly? month, int year) => month is { } date
        ? date.Year == year ? Month(date.Month) : $"{Month(date.Month)} {date.Year.ToString(CultureInfo.InvariantCulture)}"
        : throw new ArgumentNullException(nameof(month));

    private static string Month(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);

    private static string Rand(Finding finding, FactName name) => Rand(finding[name].GetValueOrDefault());

    private static string Rand(decimal amount) => "R\u00a0" + Math.Round(amount, MidpointRounding.AwayFromZero).ToString("N0", Numbers);

    private static string Percent(Finding finding, FactName name) => Percent(finding[name].GetValueOrDefault());

    private static string Percent(decimal percent) => $"{percent.ToString("0.#", CultureInfo.InvariantCulture)}%";
}

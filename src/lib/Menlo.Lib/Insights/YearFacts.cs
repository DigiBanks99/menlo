using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Insights;

/// <summary>
/// Writes down the facts behind the stories of a year, for the model.
/// </summary>
public sealed class YearFacts
{
    /// <summary>How many other lines of a category a story's facts have at most.</summary>
    public const int OtherLines = 5;

    private readonly YearResult _result;
    private readonly YearInView _view;
    private readonly bool _isOver;

    /// <summary>
    /// Gets ready to write down the facts of a year.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="result">What the rules worked out from it.</param>
    public YearFacts(HouseholdHistory history, YearResult result)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(result);

        _result = result;
        _view = new YearInView(history, history.Years.Single(year => year.Year == result.Verdict.Year), result.Inflation);
        _isOver = result.Verdict.IsOver;
        Year = AboutTheYear();
    }

    /// <summary>
    /// Writes down the facts of a story: its findings, the other lines of their category, inflation and the months that
    /// count.
    /// </summary>
    /// <param name="story">A story of the year.</param>
    public StoryFacts Of(Story story)
    {
        ArgumentNullException.ThrowIfNull(story);

        return StoryFacts.Join([Year, .. story.Findings.Select(Of), .. OthersInTheCategory(story)]);
    }

    /// <summary>
    /// Writes down every finding of the year with a short key, for the model to connect.
    /// </summary>
    public IReadOnlyList<NoticedFact> ToConnect() =>
    [
        .. _result.Stories
            .SelectMany(story => story.Findings.Select(finding => (Story: story, Finding: finding)))
            .Select((found, index) => new NoticedFact($"F{(index + 1).ToString(CultureInfo.InvariantCulture)}", found.Story, found.Finding, Of(found.Finding)))
    ];

    /// <summary>
    /// Gets what is true for the whole year, which goes with any of its findings.
    /// </summary>
    public StoryFacts Year { get; }

    private StoryFacts AboutTheYear()
    {
        IReadOnlyList<int> months = _result.Verdict.Months;
        string year = Text(_view.Year);
        List<string> facts =
        [
            _isOver ? $"This is about {year}, a year that is over." : $"This is about {year} so far.",
            $"The {(months.Count == 1 ? "month" : $"{Text(months.Count)} months")} that {(months.Count == 1 ? "counts is" : "count are")} {Wording.Months(months)}."
        ];

        if (_view.Covered.Any(month => month.Year == _view.Year - 1))
        {
            facts.Add($"The year before is {Text(_view.Year - 1)}.");
        }

        if (_view.Inflation is { } inflation)
        {
            facts.Add($"Inflation is {Wording.Percent(inflation)}.");
        }

        return new StoryFacts(facts, [], []);
    }

    private StoryFacts Of(Finding finding)
    {
        List<string> facts = [StoryText.InOneLine(finding, _view.Year, _isOver, _view.History.Members)];
        List<FigureMove> moves = [];
        List<string> names = [finding.About.Name];

        if (finding.About.CategoryId is { } id && _view.Budget.Categories.FirstOrDefault(category => category.Id == id) is { } category && category.Name != finding.About.Name)
        {
            names.Add(category.Name);
            facts.Add($"{finding.About.Name} is in the category {category.Name}.");
        }

        if (finding.Member is { } member && _view.History.Members.TryGetValue(member, out string? name))
        {
            names.Add(name);
        }

        names.AddRange((finding.Line?.KnownRises ?? []).Select(rise => rise.Trigger).OfType<string>());
        Explain(finding, facts, moves);

        return new StoryFacts([.. facts.Select(OnOneLine)], [.. names.Select(OnOneLine).Distinct()], moves);
    }

    // What the simple sentences leave out, and which way each figure went
    private void Explain(Finding finding, List<string> facts, List<FigureMove> moves)
    {
        string when = _isOver ? $"in {Text(_view.Year)}" : $"so far in {Text(_view.Year)}";
        string effect = Wording.Rand(finding.Effect);

        switch (finding.Kind)
        {
            case InsightKind.AboveInflation:
            case InsightKind.Climbing:
            case InsightKind.Jump:
                ExplainRise(finding, facts, moves);
                Up(effect);
                facts.Add($"That adds up to {effect} more {when}.");
                break;
            case InsightKind.EveryYearAgain:
                Up(Rand(FactName.ExtraAMonth));
                Up(effect);
                facts.Add($"That adds up to {effect} more in {Text(finding.CompleteYear.GetValueOrDefault())}.");
                break;
            case InsightKind.PlanIsAlwaysWrong:
                Up(Rand(FactName.OverTheYearBefore));
                Up(Rand(FactName.OverLastYear));
                break;
            case InsightKind.CostsOutgrowIncome:
                decimal income = finding[FactName.IncomePercent].GetValueOrDefault();
                Up(Wording.Percent(finding[FactName.CostsPercent].GetValueOrDefault()));
                Move(Wording.Percent(Math.Abs(income)), income);
                Up(effect);
                facts.Add($"Costs rose by {effect} more than income did.");
                break;
            case InsightKind.CannotBeCutButHurts:
                Up(effect);
                facts.Add($"In those months it went over plan by {effect} together.");
                break;
            case InsightKind.PlanAndHabitDiffer:
                facts.Add($"{effect} was paid in months without a plan for it.");
                break;
            case InsightKind.IncomeBelowPlan:
                Move(Rand(FactName.BelowAMonth), -1m);
                Move(effect, -1m);
                facts.Add($"That adds up to {effect} less than planned {when}.");
                break;
            case InsightKind.GoingWell:
                decimal more = finding[FactName.Recorded].GetValueOrDefault() - finding[FactName.Planned].GetValueOrDefault();
                Move(Wording.Rand(Math.Abs(more)), more);
                break;
        }

        string Rand(FactName name) => Wording.Rand(finding[name].GetValueOrDefault());

        void Up(string figure) => moves.Add(new FigureMove(figure, IsUp: true));

        void Move(string figure, decimal change)
        {
            if (change != 0m)
            {
                moves.Add(new FigureMove(figure, change > 0m));
            }
        }
    }

    private static void ExplainRise(Finding finding, List<string> facts, List<FigureMove> moves)
    {
        if (finding[FactName.From] is { } from && finding[FactName.To] is { } to)
        {
            moves.Add(new FigureMove(Wording.Rand(to), to > from, Wording.Rand(from)));
        }

        if (finding[FactName.AMonthNow] is not { } now || finding[FactName.AMonthBefore] is not { } before || now <= before)
        {
            return;
        }

        string percent = Wording.Percent(finding[FactName.RisePercent].GetValueOrDefault());
        moves.Add(new FigureMove(Wording.Rand(now), IsUp: true, Wording.Rand(before)));
        moves.Add(new FigureMove(Wording.Rand(now - before), IsUp: true));
        moves.Add(new FigureMove(percent, IsUp: true));

        facts.Add(finding.Kind switch
        {
            InsightKind.AboveInflation => $"A year before it was {Wording.Rand(before)} a month.",
            InsightKind.Jump => $"That is {percent} more.",
            _ => $"Over the months that count it was {Wording.Rand(now)} a month on average, and {Wording.Rand(before)} in the same months a year before, so {percent} more."
        });

        if (finding[FactName.InflationAMonth] is { } inflation && finding[FactName.RestAMonth] is { } rest && Math.Round(rest) > 0m)
        {
            facts.Add($"Inflation explains {Wording.Rand(inflation)} a month of that rise, and doesn't explain the other {Wording.Rand(rest)}.");
        }
    }

    // Only for a story within one category: what the rest of it did
    private IEnumerable<StoryFacts> OthersInTheCategory(Story story)
    {
        if (story.Findings.Select(finding => finding.About.CategoryId).Distinct().ToList() is not [{ } category])
        {
            return [];
        }

        HashSet<LineId> told = [.. story.Findings.Select(finding => finding.Line?.Id).OfType<LineId>()];
        return _view.CostLines
            .Where(line => line.CategoryId == category && !told.Contains(line.Id))
            .Select(line => Compared(line.Name, _view.Follow(line).Costs))
            .Where(line => line.Now >= 0.5m)
            .OrderByDescending(line => line.Now)
            .ThenBy(line => line.Name, StringComparer.Ordinal)
            .Take(OtherLines)
            .Select(Told);
    }

    private (string Name, decimal Now, decimal? Before) Compared(string name, CostHistory costs)
    {
        IReadOnlyList<CostMonth> all = costs.In(_view.Year);
        return costs.Comparable(_view.Year) is { Count: > 0 } months
            ? (name, months.Average(month => month.Now.Amount), months.Average(month => month.Before.Amount))
            : (name, all.Count == 0 ? 0m : all.Average(month => month.Amount), null);
    }

    private static StoryFacts Told((string Name, decimal Now, decimal? Before) line)
    {
        string name = OnOneLine(line.Name);
        string cost = $"In the same category, {name} cost {Wording.Rand(line.Now)} a month on average";
        decimal more = line.Now - line.Before.GetValueOrDefault(line.Now);
        string difference = Wording.Rand(Math.Abs(more));

        return Math.Round(more, MidpointRounding.AwayFromZero) == 0m
            ? new StoryFacts([line.Before is null ? $"{cost}." : $"{cost}, the same as a year before."], [name], [])
            : new StoryFacts([$"{cost}, {difference} {(more > 0m ? "more" : "less")} than a year before."], [name], [new FigureMove(difference, more > 0m)]);
    }

    // A name comes from a person or a bank, so it can't start a line of its own in the prompt
    private static string OnOneLine(string text) => string.Join(' ', text.Split([' ', '\t', '\r', '\n', '\v', '\f', '\u0085', '\u2028', '\u2029'], StringSplitOptions.RemoveEmptyEntries));

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}

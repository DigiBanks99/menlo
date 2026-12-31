using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Insights;

/// <summary>
/// Writes down the facts behind the stories of a year, for the model.
/// </summary>
public sealed class YearFacts
{
    // How many of the costs behind costs that outgrow income are named
    private const int LargestRises = 3;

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
    /// Writes down the facts of a story: what is true for the year, its findings, and the category they share.
    /// </summary>
    /// <param name="story">A story of the year.</param>
    public StoryFacts Of(Story story)
    {
        ArgumentNullException.ThrowIfNull(story);

        return story.Findings is [var only]
            ? StoryFacts.Join([Year, Of(only)])
            : StoryFacts.Join([Year, .. story.Findings.Select(finding => Of(finding, isJoined: true)), Together(story)]);
    }

    /// <summary>
    /// Writes down every finding of the year that isn't simply on plan with a short key, for the model to connect.
    /// </summary>
    public IReadOnlyList<NoticedFact> ToConnect() =>
    [
        .. _result.Stories
            .Where(story => !story.IsOnPlan)
            .SelectMany(story => story.Findings.Select(finding => (Story: story, Finding: finding)))
            .Select((found, index) => new NoticedFact($"F{(index + 1).ToString(CultureInfo.InvariantCulture)}", found.Story, found.Finding, Of(found.Finding)))
    ];

    /// <summary>
    /// Gets what is true for the whole year, which goes with any of its findings.
    /// </summary>
    public StoryFacts Year { get; }

    // Which months count and what the year before is only lead the model to sentences about the calendar
    private StoryFacts AboutTheYear() => new(
        [_isOver ? $"This is about {Text(_view.Year)}, a year that is over." : $"This is about {Text(_view.Year)} so far."],
        [],
        []);

    private StoryFacts Of(Finding finding, bool isJoined = false)
    {
        List<string> facts = [StoryText.InOneLine(finding, _view.Year, _isOver, _view.History.Members)];
        List<FigureMove> moves = [];
        List<string> names = [finding.About.Name];

        if (finding.About.CategoryId is { } id && _view.Budget.Categories.FirstOrDefault(category => category.Id == id) is { } category && category.Name != finding.About.Name)
        {
            names.Add(category.Name);
        }

        if (finding.Member is { } member && _view.History.Members.TryGetValue(member, out string? name))
        {
            names.Add(name);
        }

        names.AddRange((finding.Line?.KnownRises ?? []).Select(rise => rise.Trigger).OfType<string>());
        Explain(finding, isJoined, facts, names, moves);

        return new StoryFacts([.. facts.Select(OnOneLine)], [.. names.Select(OnOneLine).Distinct()], moves);
    }

    // What the simple sentences leave out, and which way each figure went
    private void Explain(Finding finding, bool isJoined, List<string> facts, List<string> names, List<FigureMove> moves)
    {
        string when = _isOver ? $"in {Text(_view.Year)}" : $"so far in {Text(_view.Year)}";
        string effect = Wording.Rand(finding.Effect);
        string name = finding.About.Name;

        switch (finding.Kind)
        {
            case InsightKind.AboveInflation:
            case InsightKind.Climbing:
            case InsightKind.Jump:
                ExplainRise(finding, facts, moves);
                AddUp($"In all, {name} cost {effect} more {when}.");
                break;
            case InsightKind.EveryYearAgain:
                Up(Rand(FactName.ExtraAMonth));
                AddUp($"In all, {name} cost {effect} more in those months of {Text(finding.CompleteYear.GetValueOrDefault())}.");
                break;
            case InsightKind.PlanIsAlwaysWrong:
                Up(Rand(FactName.OverTheYearBefore));
                Up(Rand(FactName.OverLastYear));
                facts.Add($"So the plan for {name} was too low two years in a row.");
                break;
            case InsightKind.CostsOutgrowIncome:
                decimal income = finding[FactName.IncomePercent].GetValueOrDefault();
                Up(Wording.Percent(finding[FactName.CostsPercent].GetValueOrDefault()));
                Move(Wording.Percent(Math.Abs(income)), income);
                Move(effect, -1m);
                facts.Add($"So what is left after the costs is {effect} less than in the same months a year before.");
                ExplainCosts(facts, names, moves);
                break;
            case InsightKind.CannotBeCutButHurts:
                Up(effect);
                facts.Add($"In those months together, {name} went over plan by {effect}.");
                break;
            case InsightKind.NoLineForIt:
                facts.Add($"The plan has no amount for {name}.");
                break;
            case InsightKind.PlanAndHabitDiffer:
                facts.Add($"{name} cost {effect} in the months without a plan for it.");
                facts.Add($"So the household pays for {name} in most months, and not only in the planned ones.");
                break;
            case InsightKind.IncomeBelowPlan:
                Move(Rand(FactName.BelowAMonth), -1m);
                Move(effect, -1m);
                facts.Add($"In all, {name}'s income was {effect} less than planned {when}.");
                facts.Add($"The plan counts on {name}'s income.");
                break;
            case InsightKind.GoingWell:
                decimal more = finding[FactName.Recorded].GetValueOrDefault() - finding[FactName.Planned].GetValueOrDefault();
                Move(Wording.Rand(Math.Abs(more)), more);
                if (finding.Line?.Direction == LineDirection.Income)
                {
                    facts.Add($"{name} is income, so it pays for the planned costs.");
                }

                break;
        }

        string Rand(FactName name) => Wording.Rand(finding[name].GetValueOrDefault());

        // In a joined story the model adds these up, or tells one as if it was for everything
        void AddUp(string fact)
        {
            if (!isJoined)
            {
                Up(effect);
                facts.Add(fact);
            }
        }

        void Up(string figure) => moves.Add(new FigureMove(figure, IsUp: true));

        void Move(string figure, decimal change)
        {
            if (change != 0m)
            {
                moves.Add(new FigureMove(figure, change > 0m));
            }
        }
    }

    private void ExplainRise(Finding finding, List<string> facts, List<FigureMove> moves)
    {
        if (finding[FactName.From] is { } from && finding[FactName.To] is { } to)
        {
            moves.Add(new FigureMove(Wording.Rand(to), to > from, Wording.Rand(from)));
        }

        if (finding[FactName.AMonthNow] is not { } now || finding[FactName.AMonthBefore] is not { } before || now <= before)
        {
            return;
        }

        string name = finding.About.Name;
        string percent = Wording.Percent(finding[FactName.RisePercent].GetValueOrDefault());
        moves.Add(new FigureMove(Wording.Rand(now), IsUp: true, Wording.Rand(before)));
        moves.Add(new FigureMove(Wording.Rand(now - before), IsUp: true));
        moves.Add(new FigureMove(percent, IsUp: true));

        // The simple sentences of a line that rose faster than inflation already say this
        if (finding.Kind != InsightKind.AboveInflation)
        {
            facts.Add(finding.Kind == InsightKind.Jump
                ? $"{name} went up by {Wording.Rand(now - before)} a month, or {percent}."
                : $"Compared with the same months a year before, {name} cost {Wording.Rand(now - before)} a month more on average, or {percent}.");
            if (_view.Inflation is { } prices && finding[FactName.RisePercent] < prices)
            {
                facts.Add($"{name} rose less than inflation, which was {Wording.Percent(prices)}.");
            }
        }

        if (finding[FactName.InflationAMonth] is { } inflation && finding[FactName.RestAMonth] is { } rest && Math.Round(rest) > 0m)
        {
            facts.Add($"Inflation explains {Wording.Rand(inflation)} a month of the rise in {name}, and doesn't explain the other {Wording.Rand(rest)}.");
        }
    }

    // The household wants to know what is behind it, not only that it is so
    private void ExplainCosts(List<string> facts, List<string> names, List<FigureMove> moves)
    {
        IReadOnlyList<(CostMonth Now, CostMonth Before)> months = _view.FollowAllCosts().Comparable(_view.Year);
        decimal left = months.Sum(month => YearInView.IncomeIn(_view.Budget, _view.Budget.Recorded.Household, month.Now.Month.Month) - month.Now.Amount);
        facts.Add(left >= 0m
            ? $"The income still paid for all the costs, and {Wording.Rand(left)} was left."
            : $"The costs were {Wording.Rand(-left)} more than the income.");

        List<(string Name, string More)> rises =
        [
            .. _view.CostLines
                .Select(line => (line.Name, More: _view.Follow(line).Costs.Comparable(_view.Year).Sum(month => month.Now.Amount - month.Before.Amount)))
                .Where(line => line.More >= 0.5m)
                .OrderByDescending(line => line.More)
                .ThenBy(line => line.Name, StringComparer.Ordinal)
                .Take(LargestRises)
                .Select(line => (OnOneLine(line.Name), Wording.Rand(line.More)))
        ];
        if (rises.Count > 0)
        {
            names.AddRange(rises.Select(rise => rise.Name));
            moves.AddRange(rises.Select(rise => new FigureMove(rise.More, IsUp: true)));
            facts.Add($"Compared with the same months a year before, these costs rose most: {string.Join(", ", rises.Select(rise => $"{rise.Name} by {rise.More}"))}.");
        }
    }

    // What the findings of a joined story share, and what they come to when that is one kind of figure
    private StoryFacts Together(Story story)
    {
        List<string> facts = [];
        List<string> names = [.. story.Findings.Select(finding => OnOneLine(finding.About.Name)).Distinct()];
        List<FigureMove> moves = [];

        if (names.Count > 1 && story.Findings.Select(finding => finding.About.CategoryId).Distinct().ToList() is [{ } id]
            && _view.Budget.Categories.FirstOrDefault(category => category.Id == id) is { } category)
        {
            facts.Add($"{string.Join(", ", names[..^1])} and {names[^1]} are {Text(names.Count)} things in the category {OnOneLine(category.Name)}.");
        }

        if (names.Count == story.Findings.Count && story.Findings.All(finding => finding.Kind is InsightKind.AboveInflation or InsightKind.Climbing or InsightKind.Jump))
        {
            string together = Wording.Rand(story.Findings.Sum(finding => finding.Effect));
            moves.Add(new FigureMove(together, IsUp: true));
            facts.Add($"Together they cost {together} more {(_isOver ? "in" : "so far in")} {Text(_view.Year)}.");
        }

        return new StoryFacts(facts, [], moves);
    }

    // A name comes from a person or a bank, so it can't start a line of its own in the prompt
    private static string OnOneLine(string text) => string.Join(' ', text.Split([' ', '\t', '\r', '\n', '\v', '\f', '\u0085', '\u2028', '\u2029'], StringSplitOptions.RemoveEmptyEntries));

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}

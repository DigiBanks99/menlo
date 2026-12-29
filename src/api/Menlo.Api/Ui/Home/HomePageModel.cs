using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Home;

/// <summary>
/// The home page's view model: the month, and either how it is going or why there is nothing to show.
/// </summary>
/// <param name="Month">The current month, such as "July 2026".</param>
/// <param name="DaysLeft">How much of it is left, such as "16 days left".</param>
/// <param name="Net">How the month is going, or <see langword="null"/> when there are no figures.</param>
/// <param name="Empty">What to say instead, or <see langword="null"/> when there are figures.</param>
/// <param name="Picker">Chooses whose month it is, or <see langword="null"/> when there are no figures.</param>
/// <param name="Query">The state in the address.</param>
/// <param name="Tasks">What there is to do, or <see langword="null"/> when there are no figures.</param>
/// <param name="TaskDone">Whether a task was just done.</param>
public sealed record HomePageModel(
    string Month,
    string DaysLeft,
    HomeNet? Net,
    HomeEmpty? Empty,
    HomeViewPicker? Picker = null,
    HomeQuery? Query = null,
    HomeTaskPanel? Tasks = null,
    bool TaskDone = false)
{
    /// <summary>The home page with how the month is going.</summary>
    /// <param name="today">Today's date in South Africa.</param>
    /// <param name="nets">What the month is heading for, for the household and each member.</param>
    /// <param name="tasks">What there is for the household to do.</param>
    /// <param name="query">The page's state. An unknown member shows the household's month.</param>
    /// <param name="chosen">Whether the view was just chosen in the picker.</param>
    /// <param name="taskDone">Whether a task was just done.</param>
    public static HomePageModel Of(DateOnly today, ExpectedNets nets, HomeTaskPanel tasks, HomeQuery query, bool chosen = false, bool taskDone = false)
    {
        MemberExpectedNet? member = nets.Members.FirstOrDefault(member => member.MemberId == query.Member);

        return new(
            MonthOf(today),
            DaysLeftIn(today),
            HomeNet.Of(member?.Net ?? nets.Household),
            null,
            HomeViewPicker.Of(nets, member, query, chosen),
            query with { Member = member?.MemberId },
            tasks,
            taskDone);
    }

    /// <summary>The home page in a year that has no budget, with the offer to create it.</summary>
    /// <param name="today">Today's date in South Africa.</param>
    public static HomePageModel WithoutBudget(DateOnly today)
    {
        string year = today.Year.ToString(CultureInfo.InvariantCulture);
        return new(MonthOf(today), DaysLeftIn(today), null, new HomeEmpty(
            $"There is no budget for {year}",
            "Home shows how the month is going once the year has a budget.",
            $"Create the {year} budget",
            $"/budgets?year={year}"));
    }

    /// <summary>The home page while budgets are switched off.</summary>
    /// <param name="today">Today's date in South Africa.</param>
    public static HomePageModel SwitchedOff(DateOnly today) =>
        new(MonthOf(today), DaysLeftIn(today), null, new HomeEmpty("Budgets are switched off", "Home shows how the month is going while they are on."));

    private static string MonthOf(DateOnly today) => today.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private static string DaysLeftIn(DateOnly today) => (DateTime.DaysInMonth(today.Year, today.Month) - today.Day) switch
    {
        0 => "Last day",
        1 => "1 day left",
        int days => $"{days.ToString(CultureInfo.InvariantCulture)} days left"
    };
}

/// <summary>What the home page says when it has no figures.</summary>
/// <param name="Title">What is missing.</param>
/// <param name="Message">What would change it.</param>
/// <param name="Action">The button's text, or <see langword="null"/> for no button.</param>
/// <param name="ActionUrl">Where the button goes.</param>
public sealed record HomeEmpty(string Title, string Message, string? Action = null, string? ActionUrl = null);

/// <summary>
/// How the month is going: the judgement, the two nets and what makes the difference between them.
/// </summary>
/// <param name="Judgement">The judgement in words.</param>
/// <param name="Tone">The judgement's colour.</param>
/// <param name="Expected">The expected net.</param>
/// <param name="Planned">The planned net.</param>
/// <param name="Difference">The difference in words, such as "R 700 less than planned".</param>
/// <param name="Effects">The largest effects on the net, then the rest as one.</param>
public sealed record HomeNet(
    string Judgement,
    MnlTone Tone,
    string Expected,
    string Planned,
    string Difference,
    IReadOnlyList<MnlFigure> Effects)
{
    /// <summary>How many effects are listed by name.</summary>
    public const int EffectsShown = 3;

    /// <summary>Puts an expected net in words, colours and whole rands.</summary>
    /// <param name="net">What the month is heading for.</param>
    public static HomeNet Of(ExpectedNet net)
    {
        (string judgement, MnlTone tone) = JudgementOf(net.Band);
        List<MnlFigure> effects = [.. net.Effects.Take(EffectsShown).Select(effect => FigureOf(effect.Name, effect.Amount))];
        if (net.Effects.Count > EffectsShown)
        {
            int more = net.Effects.Count - EffectsShown;
            effects.Add(FigureOf($"and {more.ToString(CultureInfo.InvariantCulture)} more", net.Effects.Skip(EffectsShown).Sum(effect => effect.Amount)));
        }

        return new HomeNet(
            judgement,
            tone,
            MoneyFormat.WholeRand(net.Expected),
            MoneyFormat.WholeRand(net.Planned),
            DifferenceOf(net.Difference),
            effects);

        // An effect against the difference stays neutral, so good news in a bad month isn't red
        MnlFigure FigureOf(string name, decimal amount) => new(
            name,
            MoneyFormat.WholeRand(amount),
            Math.Sign(amount) == Math.Sign(net.Difference) ? tone : MnlTone.Neutral);
    }

    /// <summary>The words and the colour of a judgement.</summary>
    internal static (string Judgement, MnlTone Tone) JudgementOf(VarianceBand band) => band.Name switch
    {
        nameof(VarianceBand.Better) => ("Better than plan", MnlTone.Info),
        nameof(VarianceBand.Worse) => ("Worse than plan", MnlTone.Warning),
        nameof(VarianceBand.WellWorse) => ("Well worse than plan", MnlTone.Error),
        _ => ("On plan", MnlTone.Success)
    };

    // Less than half a rand isn't worth saying: it would read "R 0 less than planned"
    private static string DifferenceOf(decimal difference) => Math.Round(difference, MidpointRounding.AwayFromZero) switch
    {
        0m => "As planned",
        < 0m => $"{MoneyFormat.WholeRand(-difference)} less than planned",
        _ => $"{MoneyFormat.WholeRand(difference)} more than planned"
    };
}

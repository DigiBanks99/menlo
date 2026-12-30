using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Purchases;
using Menlo.Api.Ui.Receipts;
using Menlo.Api.Ui.Shared;
using Menlo.Api.Ui.Statements;
using Menlo.Lib.Budget;
using Menlo.Lib.Home;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Home;

/// <summary>
/// One thing for the household to do, whatever kind it is.
/// </summary>
/// <param name="Id">What Home knows it by.</param>
/// <param name="Level">How pressing it is.</param>
/// <param name="Month">Any day in the month it belongs to.</param>
/// <param name="Icon">The kind of task.</param>
/// <param name="Title">What there is to do.</param>
/// <param name="Text">What it means while it isn't done.</param>
/// <param name="Buttons">What can be done about it, the main one first.</param>
public sealed record HomeTask(
    string Id,
    TaskLevel Level,
    DateOnly Month,
    MnlIconName Icon,
    string Title,
    string Text,
    params IReadOnlyList<HomeTaskButton> Buttons);

/// <summary>
/// A button of a task. It opens the page where the task is done, or does it there and then through one of the budget
/// page's actions, which answers with a toast and has Home load itself again.
/// </summary>
/// <param name="Text">What it says.</param>
/// <param name="Url">The page, or the action.</param>
/// <param name="Method">"get" to open a page, or the method of the action: "post" or "delete".</param>
/// <param name="Confirm">What the browser asks before the action, or <see langword="null"/> for no question.</param>
public sealed record HomeTaskButton(string Text, string Url, string Method = HomeTaskButton.Open, string? Confirm = null)
{
    private const string Open = "get";

    /// <summary>The page it opens, or <see langword="null"/> for an action.</summary>
    public string? Href => Method == Open ? Url : null;

    /// <summary>The htmx attributes of an action; none for a link.</summary>
    public IReadOnlyDictionary<string, object> Attributes
    {
        get
        {
            Dictionary<string, object> attributes = [];
            if (Method != Open)
            {
                attributes[$"hx-{Method}"] = Url;
                attributes["hx-swap"] = "none";
            }

            if (Confirm is not null)
            {
                attributes["hx-confirm"] = Confirm;
            }

            return attributes;
        }
    }
}

/// <summary>
/// The tasks on Home: what they add up to in words, and the tasks, worst first.
/// </summary>
/// <param name="Title">What matters most.</param>
/// <param name="Tasks">The tasks, in the order to show them.</param>
public sealed record HomeTaskPanel(string Title, IReadOnlyList<HomeTask> Tasks)
{
    /// <summary>The tasks as the panel shows them.</summary>
    public IReadOnlyList<MnlTask> Shown =>
    [
        .. Tasks.Select(task =>
        {
            (string level, MnlTone tone) = LevelOf(task.Level);
            return new MnlTask(task.Id, tone, level, task.Icon, task.Title, task.Text);
        })
    ];

    /// <summary>A task by what Home knows it by.</summary>
    public HomeTask this[string id] => Tasks.First(task => task.Id == id);

    /// <summary>
    /// Joins the tasks of every kind: worst first, then by kind in the order given, then the oldest month first.
    /// </summary>
    /// <param name="kinds">The tasks of each kind.</param>
    public static HomeTaskPanel Of(params IReadOnlyList<HomeTask>[] kinds)
    {
        List<HomeTask> tasks =
        [
            .. kinds
                .SelectMany((tasks, kind) => tasks.Select(task => (Task: task, Kind: kind)))
                .OrderBy(entry => entry.Task.Level)
                .ThenBy(entry => entry.Kind)
                .ThenBy(entry => entry.Task.Month)
                .Select(entry => entry.Task)
        ];

        return new HomeTaskPanel(TitleOf(tasks), tasks);
    }

    private static string TitleOf(List<HomeTask> tasks) => tasks.Count(task => task.Level == TaskLevel.Problem) switch
    {
        1 => "1 problem to deal with",
        > 1 and int problems => $"{problems.ToString(CultureInfo.InvariantCulture)} problems to deal with",
        _ when tasks.Exists(task => task.Level == TaskLevel.DoSoon) => "No problems, a few things to do soon",
        _ when tasks.Count > 0 => "Nothing urgent",
        _ => "Nothing needs your attention"
    };

    private static (string Level, MnlTone Tone) LevelOf(TaskLevel level) => level switch
    {
        TaskLevel.Problem => ("Problem", MnlTone.Error),
        TaskLevel.DoSoon => ("Do soon", MnlTone.Warning),
        _ => ("When you have time", MnlTone.Neutral)
    };
}

/// <summary>
/// The receipts to check as tasks: one for each level, however many receipts it holds.
/// </summary>
internal static class ReceiptTasks
{
    public static IReadOnlyList<HomeTask> Of(IReadOnlyList<ReceiptToCheck> receipts, DateOnly today) =>
    [
        .. receipts
            .GroupBy(receipt => TaskAge.LevelOf(receipt.Day, today))
            .Select(level => TaskOf(level.Key, [.. level.OrderBy(receipt => receipt.Day)], today))
    ];

    private static HomeTask TaskOf(TaskLevel level, List<ReceiptToCheck> receipts, DateOnly today)
    {
        ReceiptToCheck oldest = receipts[0];
        bool one = receipts.Count == 1;
        string month = HomeMonths.Name(oldest.Day, today);
        string count = one ? "1 receipt" : $"{receipts.Count.ToString(CultureInfo.InvariantCulture)} receipts";

        return new HomeTask(
            $"receipts-{level}",
            level,
            oldest.Day,
            MnlIconName.Receipt,
            level switch
            {
                TaskLevel.WhenYouHaveTime => $"{count} to check",
                TaskLevel.DoSoon => $"{count} from {month} to check",
                _ when one => $"A receipt from {month} is still unchecked",
                _ => $"{count} are still unchecked"
            },
            one ? "It isn't in the figures yet." : "They aren't in the figures yet.",
            new HomeTaskButton("Check", one ? ReceiptCheckPageModel.Url(oldest.Year, oldest.Id) : ReceiptsQuery.Path));
    }
}

/// <summary>
/// The statements with rows to decide as tasks, one for each.
/// </summary>
internal static class StatementTasks
{
    public static IReadOnlyList<HomeTask> Of(IReadOnlyList<UnfinishedStatement> statements, IReadOnlyList<MemberDto> members, DateOnly today) =>
    [
        .. statements.Select(statement => new HomeTask(
            $"statement-{statement.Id}",
            TaskAge.LevelOf(statement.Day, today),
            statement.Day,
            MnlIconName.ListChecks,
            $"Finish {HomeMonths.Name(statement.Day, today)}'s statement",
            $"{AccountOf(statement, members)}: {StatementsPresentation.Rows(statement.RowsToDecide)} {(statement.RowsToDecide == 1 ? "isn't" : "aren't")} in the figures yet.",
            new HomeTaskButton("Finish", StatementsUrls.Statement(statement.Id))))
    ];

    private static string AccountOf(UnfinishedStatement statement, IReadOnlyList<MemberDto> members) =>
        $"{StatementsPresentation.Member(members, statement.MemberId)}, {StatementsPresentation.Layout(statement.Layout).ToLowerInvariant()}";
}

/// <summary>
/// The budget's triggers, suggestions and lines that need the household as tasks, one for each. They all belong to the
/// current month, so they keep the order they are given in.
/// </summary>
internal static class BudgetTasks
{
    /// <summary>The triggers whose month has passed. The household says whether they happened.</summary>
    public static IReadOnlyList<HomeTask> OfTriggers(IReadOnlyList<OverdueTrigger> triggers, DateOnly today) =>
    [
        .. triggers.Select(trigger => new HomeTask(
            $"trigger-{trigger.TriggerId.Value}",
            TaskLevel.DoSoon,
            today,
            MnlIconName.Calendar,
            $"Did \"{trigger.Name}\" happen in {HomeMonths.Name(new DateOnly(today.Year, trigger.Month, 1), today)}?",
            "The plan already counts it.",
            new HomeTaskButton("It happened", BudgetTriggersModel.RealizeUrl(today.Year, trigger.TriggerId.Value), "post"),
            new HomeTaskButton("Move the date", BudgetLinks.Trigger(today.Year, trigger.TriggerId.Value))))
    ];

    /// <summary>The agent's suggestions.</summary>
    public static IReadOnlyList<HomeTask> OfSuggestions(IReadOnlyList<OpenSuggestion> suggestions, DateOnly today) =>
    [
        .. suggestions.Select(suggestion => new HomeTask(
            $"suggestion-{suggestion.ProposalId.Value}",
            TaskJudgement.LevelOf(suggestion.Band),
            today,
            MnlIconName.Lightbulb,
            suggestion.Name,
            suggestion.Reason,
            new HomeTaskButton("See suggestion", BudgetLinks.Proposal(today.Year, suggestion.ProposalId.Value)),
            new HomeTaskButton(
                "Dismiss",
                BudgetProposalsModel.Url(today.Year, suggestion.ProposalId.Value),
                "delete",
                BudgetProposalsModel.DismissConfirm(suggestion.Name))))
    ];

    /// <summary>The lines that are off plan.</summary>
    public static IReadOnlyList<HomeTask> OfLines(IReadOnlyList<LineOffPlan> lines, DateOnly today) =>
    [
        .. lines.Select(line => new HomeTask(
            $"line-{line.LineId.Value}",
            TaskJudgement.LevelOf(line.Judgement.Band),
            today,
            MnlIconName.TrendingUp,
            $"{line.Name} is off plan",
            line.Judgement.Text ?? PlanJudgement.Of(line.Judgement.Band).Text,
            new HomeTaskButton("See the line", UrlOf(line, today))))
    ];

    // Net pay has no row of its own: its payslip's row shows it, without payments under it
    private static string UrlOf(LineOffPlan line, DateOnly today)
    {
        Guid[] categories = [.. line.Categories.Select(category => category.Value)];

        return line.PayslipId is { } payslip
            ? BudgetLinks.Payslip(today.Year, categories, payslip.Value)
            : BudgetLinks.Line(today.Year, today.Month, categories, line.LineId.Value);
    }
}

/// <summary>
/// The purchased items to sort as one task, however many there are.
/// </summary>
internal static class PurchaseTasks
{
    public static IReadOnlyList<HomeTask> Of(int unsorted, DateOnly today) => unsorted == 0
        ? []
        :
        [
            new HomeTask(
                "items",
                TaskLevel.WhenYouHaveTime,
                today,
                MnlIconName.ShoppingBasket,
                PurchasesPresentation.ToSort(unsorted),
                unsorted == 1 ? "Menlo doesn't know what it is yet." : "Menlo doesn't know what they are yet.",
                new HomeTaskButton("Sort", PurchasesQuery.Path))
        ];
}

/// <summary>
/// How Home names a month.
/// </summary>
internal static class HomeMonths
{
    /// <summary>
    /// A month's name, with its year once the name alone could be a later month: "June", and a year later "June 2025".
    /// </summary>
    /// <param name="day">Any day in the month.</param>
    /// <param name="today">Today's date in South Africa.</param>
    public static string Name(DateOnly day, DateOnly today) =>
        day.ToString(Math.Abs(TaskAge.MonthsBetween(day, today)) < 12 ? "MMMM" : "MMMM yyyy", CultureInfo.InvariantCulture);
}

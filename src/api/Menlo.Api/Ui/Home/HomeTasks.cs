using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Receipts;
using Menlo.Api.Ui.Statements;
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
/// <param name="Action">What its button says.</param>
/// <param name="ActionUrl">The page where it is done.</param>
public sealed record HomeTask(
    string Id,
    TaskLevel Level,
    DateOnly Month,
    MnlIconName Icon,
    string Title,
    string Text,
    string Action,
    string ActionUrl);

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
            "Check",
            one ? ReceiptCheckPageModel.Url(oldest.Year, oldest.Id) : ReceiptsQuery.Path);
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
            "Finish",
            StatementsUrls.Statement(statement.Id)))
    ];

    private static string AccountOf(UnfinishedStatement statement, IReadOnlyList<MemberDto> members) =>
        $"{StatementsPresentation.Member(members, statement.MemberId)}, {StatementsPresentation.Layout(statement.Layout).ToLowerInvariant()}";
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

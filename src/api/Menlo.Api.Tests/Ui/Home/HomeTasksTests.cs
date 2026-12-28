using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Home;
using Menlo.Lib.Home;
using Menlo.Lib.Statements.Enums;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Http;

namespace Menlo.Api.Tests.Ui.Home;

/// <summary>
/// What Home's tasks say and the order they come in, with today pinned to 15 July 2026.
/// </summary>
public sealed class HomeTasksTests : TestFixture
{
    private static readonly DateOnly Today = new(2026, 7, 15);
    private static readonly Guid MemberA = Guid.NewGuid();

    [Test]
    [Arguments("2026-07-01", 1, "1 receipt to check")]
    [Arguments("2026-08-01", 1, "1 receipt to check")]
    [Arguments("2026-07-01", 2, "2 receipts to check")]
    [Arguments("2026-06-30", 1, "1 receipt from June to check")]
    [Arguments("2026-06-30", 2, "2 receipts from June to check")]
    [Arguments("2026-05-31", 1, "A receipt from May is still unchecked")]
    [Arguments("2026-05-31", 3, "3 receipts are still unchecked")]
    [Arguments("2025-08-01", 1, "A receipt from August is still unchecked")]
    [Arguments("2025-07-31", 1, "A receipt from July 2025 is still unchecked")]
    public void ReceiptsOfOneLevelAreOneTask(string day, int count, string title)
    {
        HomeTask task = ReceiptTasks.Of([.. Enumerable.Range(1, count).Select(_ => Receipt(day))], Today).ShouldHaveSingleItem();

        task.Title.ShouldBe(title);
        task.Text.ShouldBe(count == 1 ? "It isn't in the figures yet." : "They aren't in the figures yet.");
        task.Action.ShouldBe("Check");
    }

    [Test]
    public void CheckOpensTheOneReceiptOrTheReceiptsPage()
    {
        ReceiptToCheck receipt = Receipt("2026-05-31");

        ReceiptTasks.Of([receipt], Today).Single().ActionUrl.ShouldBe($"/receipts/2026/{receipt.Id}");
        ReceiptTasks.Of([receipt, Receipt("2026-04-01")], Today).Single().ActionUrl.ShouldBe("/receipts");
    }

    [Test]
    [Arguments("2026-06-30", 6, "Finish June's statement", "Member A, credit card: 6 rows aren't in the figures yet.")]
    [Arguments("2025-06-30", 1, "Finish June 2025's statement", "Member A, credit card: 1 row isn't in the figures yet.")]
    public void AStatementNamesItsMonthItsAccountAndItsRows(string day, int rows, string title, string text)
    {
        UnfinishedStatement statement = Statement(day, rows);

        HomeTask task = StatementTasks.Of([statement], [new MemberDto(MemberA, "Member A")], Today).Single();

        task.ShouldSatisfyAllConditions(
            t => t.Title.ShouldBe(title),
            t => t.Text.ShouldBe(text),
            t => t.Action.ShouldBe("Finish"),
            t => t.ActionUrl.ShouldBe($"/statements/{statement.Id}"));
    }

    [Test]
    [Arguments(0, 0, 0, "Nothing needs your attention")]
    [Arguments(0, 0, 2, "Nothing urgent")]
    [Arguments(0, 1, 2, "No problems, a few things to do soon")]
    [Arguments(1, 1, 0, "1 problem to deal with")]
    [Arguments(2, 1, 1, "2 problems to deal with")]
    public void TheTitleSaysWhatMattersMost(int problems, int soon, int later, string title) =>
        HomeTaskPanel.Of(
        [
            .. Enumerable.Repeat("2026-05-31", problems)
                .Concat(Enumerable.Repeat("2026-06-30", soon))
                .Concat(Enumerable.Repeat("2026-07-01", later))
                .Select(StatementTask)
        ]).Title.ShouldBe(title);

    [Test]
    public void TasksAreWorstFirstThenByKindThenTheOldestMonthFirst()
    {
        HomeTaskPanel panel = HomeTaskPanel.Of(
            ReceiptTasks.Of([Receipt("2026-07-01"), Receipt("2026-06-02"), Receipt("2026-05-02"), Receipt("2026-03-02")], Today),
            [.. new[] { "2026-07-10", "2026-06-10", "2026-05-10", "2026-02-10" }.Select(StatementTask)]);

        panel.Shown.Select(task => (task.Title, task.Tone, task.Level)).ShouldBe(
        [
            ("2 receipts are still unchecked", MnlTone.Error, "Problem"),
            ("Finish February's statement", MnlTone.Error, "Problem"),
            ("Finish May's statement", MnlTone.Error, "Problem"),
            ("1 receipt from June to check", MnlTone.Warning, "Do soon"),
            ("Finish June's statement", MnlTone.Warning, "Do soon"),
            ("1 receipt to check", MnlTone.Neutral, "When you have time"),
            ("Finish July's statement", MnlTone.Neutral, "When you have time")
        ]);
    }

    [Test]
    [Arguments("", "/")]
    [Arguments("?task=2", "/?task=2")]
    [Arguments("?all=true", "/?all=true")]
    [Arguments("?all=nonsense&task=nonsense", "/")]
    [Arguments("?view=6f9619ff-8b86-d011-b42d-00c04fc964ff&task=3&all=true", "/?view=6f9619ff-8b86-d011-b42d-00c04fc964ff&task=3&all=true")]
    public void TheAddressKeepsTheViewAndTheTask(string query, string url)
    {
        DefaultHttpContext context = new();
        context.Request.QueryString = new QueryString(query);

        HomeQuery.From(context.Request).Url().ShouldBe(url);
    }

    private static ReceiptToCheck Receipt(string day) => new(Guid.NewGuid(), 2026, Day(day));

    private static UnfinishedStatement Statement(string day, int rows = 1) => new(Guid.NewGuid(), MemberA, StatementLayout.CreditCard, Day(day), rows);

    private static HomeTask StatementTask(string day) => StatementTasks.Of([Statement(day)], [], Today).Single();

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd");
}

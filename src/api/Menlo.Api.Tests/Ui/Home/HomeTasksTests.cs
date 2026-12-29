using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Home;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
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
        task.Buttons.Single().Text.ShouldBe("Check");
    }

    [Test]
    public void CheckOpensTheOneReceiptOrTheReceiptsPage()
    {
        ReceiptToCheck receipt = Receipt("2026-05-31");

        ReceiptTasks.Of([receipt], Today).Single().Buttons.Single().Href.ShouldBe($"/receipts/2026/{receipt.Id}");
        ReceiptTasks.Of([receipt, Receipt("2026-04-01")], Today).Single().Buttons.Single().Href.ShouldBe("/receipts");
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
            t => t.Buttons.ShouldBe([new HomeTaskButton("Finish", $"/statements/{statement.Id}")]));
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
    public void ATriggerAsksIfItHappenedInItsMonth()
    {
        OverdueTrigger trigger = new(TriggerId.NewId(), "Tenant moves in", 6);
        string id = trigger.TriggerId.Value.ToString();

        HomeTask task = BudgetTasks.OfTriggers([trigger], Today).Single();

        task.ShouldSatisfyAllConditions(
            t => t.Title.ShouldBe("Did \"Tenant moves in\" happen in June?"),
            t => t.Text.ShouldBe("The plan already counts it."),
            t => t.Level.ShouldBe(TaskLevel.DoSoon),
            t => t.Buttons.ShouldBe(
            [
                new HomeTaskButton("It happened", $"/budgets/2026/triggers/{id}/realize", "post"),
                new HomeTaskButton("Move the date", $"/budgets?year=2026&panel=triggers#trigger-{id}")
            ]));
    }

    [Test]
    public void ASuggestionIsNamedWithItsReasonAndAsksBeforeItIsDismissed()
    {
        OpenSuggestion suggestion = Suggestion("Plan for what Fuel costs", VarianceBand.WellWorse);
        string id = suggestion.ProposalId.Value.ToString();

        HomeTask task = BudgetTasks.OfSuggestions([suggestion], Today).Single();

        task.ShouldSatisfyAllConditions(
            t => t.Title.ShouldBe("Plan for what Fuel costs"),
            t => t.Text.ShouldBe("Fuel was over."),
            t => t.Level.ShouldBe(TaskLevel.Problem),
            t => t.Buttons.ShouldBe(
            [
                new HomeTaskButton("See suggestion", $"/budgets?year=2026&panel=proposals#proposal-{id}"),
                new HomeTaskButton(
                    "Dismiss",
                    $"/budgets/2026/proposals/{id}",
                    "delete",
                    "Dismiss Plan for what Fuel costs and the changes in it? The plan stays as it is.")
            ]));
    }

    [Test]
    [Arguments("R600 over this month", "R600 over this month")]
    [Arguments(null, "Worse than plan")]
    public void ALineSaysWhatIsOffAndOpensItsPayments(string? judgement, string text)
    {
        CategoryId car = CategoryId.NewId();
        CategoryId running = CategoryId.NewId();
        LineOffPlan line = new(LineId.NewId(), "Fuel", new LineJudgement(VarianceBand.Worse, judgement), [car, running]);
        string id = line.LineId.Value.ToString();

        HomeTask task = BudgetTasks.OfLines([line], Today).Single();

        task.ShouldSatisfyAllConditions(
            t => t.Title.ShouldBe("Fuel is off plan"),
            t => t.Text.ShouldBe(text),
            t => t.Level.ShouldBe(TaskLevel.DoSoon),
            t => t.Buttons.ShouldBe([new HomeTaskButton("See the line", $"/budgets?year=2026&open={car.Value},{running.Value}&pay={id}-7#line-{id}")]));
    }

    [Test]
    public void NetPayOpensItsPayslip()
    {
        CategoryId payslips = CategoryId.NewId();
        PayslipId payslip = PayslipId.NewId();
        LineOffPlan line = new(LineId.NewId(), "Main job net pay", new LineJudgement(VarianceBand.Worse, null), [payslips], payslip);

        BudgetTasks.OfLines([line], Today).Single().Buttons.Single().Href
            .ShouldBe($"/budgets?year=2026&open={payslips.Value}#payslip-{payslip.Value}");
    }

    [Test]
    public void WithinALevelTheKindsHaveAnOrderAndTheBudgetsTasksKeepTheirs()
    {
        HomeTaskPanel panel = HomeTaskPanel.Of(
            BudgetTasks.OfTriggers([new(TriggerId.NewId(), "Tenant moves in", 6)], Today),
            ReceiptTasks.Of([Receipt("2026-06-02"), Receipt("2026-05-02")], Today),
            [StatementTask("2026-06-10"), StatementTask("2026-05-10")],
            BudgetTasks.OfSuggestions([Suggestion("Cut Food", VarianceBand.WellWorse), Suggestion("Cut Fuel", VarianceBand.Worse), Suggestion("Cut Gym", VarianceBand.OnPlan), Suggestion("Cut Club", VarianceBand.OnPlan)], Today),
            BudgetTasks.OfLines([Line("Water", VarianceBand.WellWorse), Line("School", VarianceBand.Worse), Line("Clothes", VarianceBand.Worse)], Today));

        panel.Shown.Select(task => (task.Level, task.Title)).ShouldBe(
        [
            ("Problem", "A receipt from May is still unchecked"),
            ("Problem", "Finish May's statement"),
            ("Problem", "Cut Food"),
            ("Problem", "Water is off plan"),
            ("Do soon", "Did \"Tenant moves in\" happen in June?"),
            ("Do soon", "1 receipt from June to check"),
            ("Do soon", "Finish June's statement"),
            ("Do soon", "Cut Fuel"),
            ("Do soon", "School is off plan"),
            ("Do soon", "Clothes is off plan"),
            ("When you have time", "Cut Gym"),
            ("When you have time", "Cut Club")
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

    private static OpenSuggestion Suggestion(string name, VarianceBand band) => new(ProposalId.NewId(), name, "Fuel was over.", band);

    private static LineOffPlan Line(string name, VarianceBand band) => new(LineId.NewId(), name, new LineJudgement(band, null), [CategoryId.NewId()]);

    private static ReceiptToCheck Receipt(string day) => new(Guid.NewGuid(), 2026, Day(day));

    private static UnfinishedStatement Statement(string day, int rows = 1) => new(Guid.NewGuid(), MemberA, StatementLayout.CreditCard, Day(day), rows);

    private static HomeTask StatementTask(string day) => StatementTasks.Of([Statement(day)], [], Today).Single();

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd");
}

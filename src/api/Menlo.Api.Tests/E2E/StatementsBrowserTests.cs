using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Receipts;
using Menlo.Api.Tests.Statements;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Uploading a made-up statement in a real browser, seeing its rows, and discarding it.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[NotInParallel(["Receipts", "Statements"])]
[Category("E2E")]
public sealed class StatementsBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    [Test]
    public async Task AMemberUploadsAStatementSeesItsRowsAndDiscardsIt()
    {
        await using AppSession app = await browser.StartAsync(StatementHosts.Create(fixture));
        IPage page = app.Page;
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();

        await page.GotoAsync("/statements");
        await UploadAsync("notes.txt", "a text file"u8.ToArray());
        await Expect(page.GetByTestId("error-statement")).ToContainTextAsync("isn't a PDF");

        await UploadAsync("statement.pdf", TestStatement.ChequeSample().ToPdf());
        await ItShouldShowTheRowsOnTheStatementsPage();

        await page.GetByTestId("statement-close").ClickAsync();
        await app.HtmxIdleAsync();
        await page.GetByTestId("statement-item").ClickAsync();
        await app.HtmxIdleAsync();

        await page.GetByTestId("statement-discard").ClickAsync();
        await ItShouldGoBackToAnEmptyList();

        app.CspViolations.ShouldBeEmpty();
        app.BrowserErrors.ShouldBeEmpty();

        async Task UploadAsync(string name, byte[] file)
        {
            await page.GetByTestId("statement-file").SetInputFilesAsync(new FilePayload { Name = name, MimeType = "application/pdf", Buffer = file });
            await page.GetByTestId("statement-upload").ClickAsync();
            await app.HtmxIdleAsync();
        }

        async Task ItShouldShowTheRowsOnTheStatementsPage()
        {
            await Expect(page).ToHaveURLAsync(new Regex("/statements/[0-9a-f-]{36}$"));
            await Expect(page.GetByTestId("statement-row")).ToHaveCountAsync(4);
            await Expect(page.GetByTestId("statement-row-unread")).ToHaveCountAsync(1);
            await Expect(page.GetByTestId("statement-row-gap")).ToHaveCountAsync(1);
        }

        async Task ItShouldGoBackToAnEmptyList()
        {
            await Expect(page).ToHaveURLAsync(new Regex("/statements$"));
            await Expect(page.GetByTestId("statements-empty")).ToBeVisibleAsync();
        }
    }

    [Test]
    public async Task AMemberCorrectsALineConfirmsAndSeesTheActualsChange()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await home.TypeInAsync(home.Transport, new DateOnly(home.Year, 2, 10), 40m, "corner shop");
        await home.UploadAsync(home.Cheque()
            .Row("02 Mar", "Corner Shop 12", "250.00")
            .Row("03 Mar", "Bakery", "60.00")
            .Row("04 Mar", "Own Savings", "500.00"));
        await using AppSession app = await browser.StartAsync(StatementHosts.Create(fixture, keepStatements: true));
        IPage page = app.Page;
        ILocator rows = page.GetByTestId("statement-row");
        ILocator navBadge = page.GetByTestId("mnl-nav-badge-/budgets");

        await page.GotoAsync($"/budgets?year={home.Year}&panel=payments");
        await Expect(navBadge).ToContainTextAsync("1");
        await page.GetByTestId("rail-statement").ClickAsync();
        await app.HtmxIdleAsync();
        await Expect(rows.Nth(0).GetByTestId("statement-row-outcome")).ToContainTextAsync("Travel · Transport");
        await Expect(page.GetByTestId("statement-confirm")).ToContainTextAsync("Record 1 payment");

        await CorrectTheFirstRowsLineAsync();
        await PickALineAndLeaveARowOutOneRightAfterTheOtherAsync();
        await page.GetByTestId("statement-confirm").ClickAsync();
        await Expect(page.GetByTestId("statement-finished")).ToBeVisibleAsync();
        await Expect(navBadge).ToBeHiddenAsync();
        await app.HtmxIdleAsync();

        await page.GotoAsync($"/budgets?year={home.Year}&open=all&pay={home.Groceries}-3");
        await Expect(page.GetByTestId("budget-payments")).ToContainTextAsync("Corner Shop 12");
        await Expect(page.Locator(".budget-grid").GetByText("310").First).ToBeVisibleAsync();

        app.CspViolations.ShouldBeEmpty();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task CorrectTheFirstRowsLineAsync()
        {
            await rows.Nth(0).GetByTestId("statement-row-change").ClickAsync();
            ILocator form = page.GetByTestId("statement-row-form");
            await form.GetByTestId("statement-row-split-target").SelectOptionAsync($"line:{home.Groceries}");
            await form.GetByTestId("statement-row-save").ClickAsync();
            await Expect(rows.Nth(0).GetByTestId("statement-row-outcome")).ToContainTextAsync("Food · Groceries");
        }

        // The second save waits for the first, and goes out with the version that one left behind
        async Task PickALineAndLeaveARowOutOneRightAfterTheOtherAsync()
        {
            await rows.Nth(1).GetByTestId("statement-row-line").SelectOptionAsync($"line:{home.Groceries}");
            await rows.Nth(2).GetByTestId("statement-row-quick").ClickAsync();
            await Expect(page.GetByTestId("statement-confirm")).ToContainTextAsync("Record 2 payments, leave out 1");
            await Expect(page.GetByTestId("statement-left")).ToHaveCountAsync(0);
        }
    }

    [Test]
    public async Task ConfirmGoesAheadOfTheSearchForSuggestions()
    {
        ScriptedModel model = new(_ => ScriptedModel.Says("{}"))
        {
            Suggests = async (_, _, cancellationToken) =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return await ScriptedModel.Says("{}");
            }
        };
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Bakery", "60.00"));
        await using AppSession app = await browser.StartAsync(
            StatementHosts.Create(fixture, keepStatements: true, model: model, mappingTimeout: TimeSpan.FromMinutes(5)));
        IPage page = app.Page;
        await page.GotoAsync(url);
        await page.GetByTestId("statement-row").Nth(1).GetByTestId("statement-row-quick").ClickAsync();
        await Expect(page.GetByTestId("statement-confirm")).ToHaveTextAsync("Leave out 1");
        TaskCompletionSource searching = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync(new Regex("/suggestions"), _ => searching.TrySetResult());

        await searching.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await page.GetByTestId("statement-confirm").ClickAsync();

        await Expect(page.GetByTestId("statement-done")).ToBeVisibleAsync();
        app.CspViolations.ShouldBeEmpty();
    }

    [Test]
    public async Task SuggestedLinesAppearWhileTheMemberWorks()
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedModel model = new(_ => ScriptedModel.Says("{}"))
        {
            Suggests = async (_, _, cancellationToken) =>
            {
                await answer.Task.WaitAsync(cancellationToken);
                return await ScriptedModel.Says("""{ "merchants": [ { "merchant": 1, "line": "L1" }, { "merchant": 2, "line": "L1" } ] }""");
            }
        };
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Bakery", "60.00"));
        await using AppSession app = await browser.StartAsync(
            StatementHosts.Create(fixture, keepStatements: true, model: model, mappingTimeout: TimeSpan.FromSeconds(30)));
        IPage page = app.Page;
        ILocator rows = page.GetByTestId("statement-row");

        await page.GotoAsync(url);
        await Expect(page.GetByTestId("statement-suggesting")).ToBeVisibleAsync();
        await rows.Nth(1).GetByTestId("statement-row-change").ClickAsync();
        ILocator note = page.GetByTestId("statement-row-note-input");
        await note.FillAsync("Birthday cake");
        answer.SetResult();

        await Expect(rows.Nth(0).GetByTestId("statement-row-suggested")).ToBeVisibleAsync();
        await Expect(rows.Nth(0).GetByTestId("statement-row-line")).ToHaveValueAsync($"line:{home.Groceries}");
        await Expect(page.GetByTestId("statement-suggesting")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("statement-confirm")).ToHaveTextAsync("Record 2 payments, including 2 suggested lines");
        await Expect(note).ToHaveValueAsync("Birthday cake", new() { Timeout = 1000 });
        await rows.Nth(0).GetByTestId("statement-row-line").SelectOptionAsync($"line:{home.Transport}");
        await Expect(page.GetByTestId("statement-confirm")).ToHaveTextAsync("Record 2 payments, including 1 suggested line");
        await Expect(rows.Nth(0).GetByTestId("statement-row-suggested")).ToHaveCountAsync(0);

        app.CspViolations.ShouldBeEmpty();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task ALineMarkedNothingThisMonthLeavesTheReport()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await home.PlanAsync(home.Groceries, 3, 3_000m);
        string url = await home.UploadAsync(home.Cheque(lastDay: 31).Row("02 Mar", "Own Savings", "500.00"));
        await using AppSession app = await browser.StartAsync(StatementHosts.Create(fixture, keepStatements: true));
        IPage page = app.Page;

        await page.GotoAsync(url);
        await page.GetByTestId("statement-row-quick").ClickAsync();
        await Expect(page.GetByTestId("statement-confirm")).ToContainTextAsync("Leave out 1");
        await page.GetByTestId("statement-confirm").ClickAsync();
        await page.GetByTestId("statement-not-found").ClickAsync();
        await Expect(page.GetByTestId("not-found-line")).ToContainTextAsync("Food · Groceries");
        await page.GetByTestId("not-found-line").ClickAsync();
        await page.GetByTestId("budget-payments-nothing").ClickAsync();
        await Expect(page.GetByTestId("budget-payments-nothing")).ToHaveCountAsync(0);
        await page.GotoAsync($"/statements/not-found?year={home.Year}");

        await Expect(page.GetByTestId("not-found-nothing")).ToHaveTextAsync("Every planned line has a payment.");
        app.CspViolations.ShouldBeEmpty();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }
}

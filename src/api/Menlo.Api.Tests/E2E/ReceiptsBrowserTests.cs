using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Receipts;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Sending a photo of a slip in a real browser, with the model server stubbed: the rail's Payments section, the status
/// moving live over server-sent events, the count on the navigation, and the receipts page.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[NotInParallel("Receipts")]
[Category("E2E")]
public sealed class ReceiptsBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private const string Slip = """
        { "total": 89.90, "date": "2026-11-27", "merchant": "Corner Shop",
          "isRefund": false, "lines": [ { "description": "Bread", "amount": 19.90 } ],
          "unreadLines": 0, "sawMoreThanOneTotal": false }
        """;

    [Test]
    public async Task AMemberSendsAPhotoAndSeesItReadyToCheck()
    {
        int year = TestYears.Next();
        TaskCompletionSource modelMayAnswer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedModel model = new(async _ =>
        {
            await modelMayAnswer.Task;
            return await ScriptedModel.Says(Slip);
        });
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero), model));
        IPage page = app.Page;
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        List<string> diag = [];
        page.Request += (_, r) => diag.Add($"req {r.Method} {r.Url}");
        page.Response += (_, r) => diag.Add($"res {r.Status} {r.Url}");
        page.RequestFailed += (_, r) => diag.Add($"fail {r.Url} {r.Failure}");
        page.Console += (_, m) => diag.Add($"console {m.Type} {m.Text}");
        ILocator status = page.GetByTestId("receipt-status");
        ILocator navBadge = page.GetByTestId("mnl-nav-badge-/budgets");

        await page.GotoAsync("/budgets");
        await page.GetByTestId("budget-create").ClickAsync();
        await app.HtmxIdleAsync();
        await page.GetByTestId("budget-rail-payments").ClickAsync();
        await ItShouldOfferToTakeAPhotoWithoutForcingTheCamera();

        await page.GetByTestId("receipt-photos").SetInputFilesAsync(
            new FilePayload { Name = "slip.jpg", MimeType = "image/jpeg", Buffer = TestPhotos.Jpeg() });
        await page.GetByTestId("receipt-send").ClickAsync();
        await ItShouldSayTheSlipIsBeingRead();
        await ItShouldShowItReadingAndCountItOnTheNavigationAndTheRail();

        modelMayAnswer.SetResult();
        await ItShouldMoveItToReadyToCheckWithoutAReload();

        await page.GetByTestId("all-receipts").ClickAsync();
        await ItShouldListItOnAllReceiptsWithTheCount();
        await app.HtmxIdleAsync();

        await page.GetByTestId("receipt-discard").ClickAsync();
        await ItShouldDiscardItAndClearTheCount();
        await app.HtmxIdleAsync();

        diag.Add("before " + await page.EvaluateAsync<string>("() => `${window.__menloXhrInFlight} ${document.querySelector('[data-testid=receipts-close]')?.outerHTML}`"));
        await page.GetByTestId("receipts-close").ClickAsync();
        try
        {
            await ItShouldCloseBackToTheBudgetView();
        }
        catch (Exception e)
        {
            await Task.Delay(25000);
            diag.Add("after25s " + page.Url + " " + await page.EvaluateAsync<string>("() => `${window.__menloXhrInFlight} ${document.body.className}`"));
            throw new Exception("DIAG " + string.Join(" || ", diag), e);
        }

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldOfferToTakeAPhotoWithoutForcingTheCamera()
        {
            ILocator input = page.GetByTestId("receipt-photos");
            await Expect(input).ToHaveAttributeAsync("accept", "image/*");
            await Expect(input).ToHaveAttributeAsync("multiple", string.Empty);
            await Expect(input).Not.ToHaveAttributeAsync("capture", new Regex(".*"));
        }

        async Task ItShouldSayTheSlipIsBeingRead() =>
            await Expect(page.GetByTestId("receipt-upload-sent")).ToHaveTextAsync("Reading the slip… You can close this.");

        async Task ItShouldShowItReadingAndCountItOnTheNavigationAndTheRail()
        {
            await Expect(status).ToHaveCountAsync(1);
            await Expect(status).ToContainTextAsync("Reading");
            await Expect(navBadge).ToContainTextAsync("1");
            await Expect(page.GetByTestId("budget-rail-count")).ToContainTextAsync("1");
        }

        async Task ItShouldMoveItToReadyToCheckWithoutAReload()
        {
            await Expect(status).ToContainTextAsync("Ready to check");
            await Expect(navBadge).ToContainTextAsync("1");
        }

        async Task ItShouldListItOnAllReceiptsWithTheCount()
        {
            await Expect(page).ToHaveURLAsync(new Regex("/receipts\\?view="));
            await Expect(page.GetByTestId("receipts-title")).ToHaveTextAsync("All receipts");
            await Expect(status).ToContainTextAsync("Ready to check");
            await Expect(page.GetByTestId("receipts-page-count")).ToContainTextAsync("1");
        }

        async Task ItShouldDiscardItAndClearTheCount()
        {
            await Expect(page.GetByTestId("receipts-empty")).ToHaveTextAsync("No receipts waiting.");
            await Expect(page.GetByTestId("receipt-row")).ToHaveCountAsync(0);
            await Expect(navBadge).ToBeHiddenAsync();
            await Expect(page.GetByTestId("receipts-page-count")).ToBeHiddenAsync();
        }

        async Task ItShouldCloseBackToTheBudgetView()
        {
            await Expect(page).ToHaveURLAsync(new Regex($"/budgets\\?year={year}&panel=payments$"));
            await Expect(page.GetByTestId("receipts-rail")).ToBeVisibleAsync();
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }
}

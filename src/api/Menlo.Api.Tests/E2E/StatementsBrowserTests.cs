using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Statements;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Uploading a made-up statement in a real browser, seeing its rows, and discarding it.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[NotInParallel("Statements")]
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
}

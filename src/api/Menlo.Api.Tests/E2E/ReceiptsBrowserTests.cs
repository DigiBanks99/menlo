using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Api.Tests.Receipts;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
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
    // Reading runs in the background (the photo is converted, then the model reads and maps it), so on a cold runner it
    // can take longer than an assertion's default 5 seconds even though it finishes. Only waits on the read use this.
    private static readonly LocatorAssertionsToContainTextOptions UntilRead = new() { Timeout = 20_000 };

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

        await page.GetByTestId("receipts-close").ClickAsync();
        await ItShouldCloseBackToTheBudgetView();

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
            await Expect(status).ToContainTextAsync("Ready to check", UntilRead);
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

    [Test]
    public async Task AMemberChecksAReadReceiptAndSavesItAsAPaymentOnItsLines()
    {
        int year = TestYears.Next();
        // Lines sort by path, so the model is offered L1 Home / Food / Groceries and L2 Home / Utilities / Water: it puts
        // both items on L1, which leaves R30 of the R80 total for the member to place
        ScriptedModel model = new(_ => ScriptedModel.Says($$"""
            { "total": 80, "date": "{{year}}-03-14", "merchant": "Pick n Pay", "isRefund": false,
              "lines": [ { "description": "Bread", "amount": 20 }, { "description": "Milk", "amount": 30 } ],
              "unreadLines": 0, "sawMoreThanOneTotal": false }
            """))
        {
            Maps = _ => ScriptedModel.Says("""
                { "items": [ { "item": 1, "line": "L1", "category": "none" }, { "item": 2, "line": "L1", "category": "none" } ] }
                """)
        };
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero), model));
        IPage page = app.Page;
        (Guid groceries, Guid water) = await BudgetAsync(app.Services, year);
        string view = $"/budgets?year={year}&panel=payments";

        await page.GotoAsync(view);
        await page.GetByTestId("receipt-photos").SetInputFilesAsync(
            new FilePayload { Name = "slip.jpg", MimeType = "image/jpeg", Buffer = TestPhotos.Jpeg(400, 600) });
        await page.GetByTestId("receipt-send").ClickAsync();
        await Expect(page.GetByTestId("receipt-status")).ToContainTextAsync("Ready to check", UntilRead);

        await page.GetByTestId("receipt-check").ClickAsync();
        await ItShouldOpenTheCheckPageWithThePhotoBesideTheFilledInForm();
        await ItShouldShowThePhotoFullScreenOnATapAndCloseIt();

        await ItShouldSendTheMemberBackToTheViewOnClose();
        await page.GetByTestId("receipt-check").ClickAsync();

        await page.GetByTestId("budget-payment-split-target").Nth(1).SelectOptionAsync($"line:{water}");
        await app.HtmxIdleAsync();
        await page.GetByTestId("budget-payment-save").ClickAsync();
        await ItShouldSaveItBackToTheBudgetViewWithNoReceiptsLeft();
        await ItShouldHaveRecordedThePaymentOnItsLines();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldOpenTheCheckPageWithThePhotoBesideTheFilledInForm()
        {
            await Expect(page).ToHaveURLAsync(new Regex($"/receipts/{year}/[0-9a-f-]{{36}}$"));
            await Expect(page.GetByTestId("receipt-check-title")).ToHaveTextAsync("Check receipt");
            await Expect(page.GetByTestId("mnl-photo")).ToHaveCountAsync(1);
            await Expect(page.GetByTestId("budget-payment-amount")).ToHaveValueAsync("80.00");
            await Expect(page.GetByTestId("budget-payment-date")).ToHaveValueAsync($"{year}-03-14");
            await Expect(page.GetByTestId("budget-payment-note")).ToHaveValueAsync("Pick n Pay");
            await Expect(page.GetByTestId("budget-payment-split")).ToHaveCountAsync(2);
            await Expect(page.GetByTestId("budget-payment-split-target").First).ToHaveValueAsync($"line:{groceries}");
            await Expect(page.GetByTestId("receipt-check-message")).ToHaveTextAsync(["The items add up to R50, the slip says R80", "R30 not sorted"]);
            await Expect(page.Locator("[data-testid='mnl-photo'] img")).ToHaveJSPropertyAsync("complete", true);

            // Beside each other on a computer: the form starts to the right of where the photo ends
            LocatorBoundingBoxResult? photo = await page.GetByTestId("mnl-photo").BoundingBoxAsync();
            LocatorBoundingBoxResult? form = await page.GetByTestId("budget-payment-form").BoundingBoxAsync();
            form!.X.ShouldBeGreaterThanOrEqualTo(photo!.X + photo.Width);
        }

        async Task ItShouldShowThePhotoFullScreenOnATapAndCloseIt()
        {
            await page.SetViewportSizeAsync(390, 800);
            await Expect(page.GetByTestId("mnl-photo-full")).ToBeHiddenAsync();
            await page.GetByTestId("mnl-photo").ClickAsync();
            await Expect(page.GetByTestId("mnl-photo-full")).ToBeVisibleAsync();
            await page.GetByTestId("mnl-photo-close").ClickAsync();
            await Expect(page.GetByTestId("mnl-photo-full")).ToBeHiddenAsync();
            await page.SetViewportSizeAsync(1280, 800);
        }

        async Task ItShouldSendTheMemberBackToTheViewOnClose()
        {
            await page.GetByTestId("receipt-check-close").ClickAsync();
            await Expect(page).ToHaveURLAsync(new Regex($"/budgets\\?year={year}&panel=payments$"));
            await Expect(page.GetByTestId("receipt-check")).ToBeVisibleAsync();
        }

        async Task ItShouldSaveItBackToTheBudgetViewWithNoReceiptsLeft()
        {
            await Expect(page).ToHaveURLAsync(new Regex($"/budgets\\?year={year}&panel=payments$"));
            await Expect(page.GetByTestId("receipt-row")).ToHaveCountAsync(0);
        }

        async Task ItShouldHaveRecordedThePaymentOnItsLines()
        {
            using IServiceScope scope = app.Services.CreateScope();
            PaymentHandlers payments = scope.ServiceProvider.GetRequiredService<PaymentHandlers>();
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;

            (await payments.ListForLineAsync(year, groceries, 3, cancellation)).Value.Select(p => (p.SplitAmount, p.Note)).ShouldBe([(50m, "Pick n Pay")]);
            (await payments.ListForLineAsync(year, water, 3, cancellation)).Value.Select(p => p.SplitAmount).ShouldBe([30m]);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    // A budget with Groceries under Home / Food and Water under Home / Utilities
    private static async Task<(Guid Groceries, Guid Water)> BudgetAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value.Id;
        Guid food = (await budgets.AddCategoryAsync(year, "Food", home, cancellation)).Value.Id;
        Guid utilities = (await budgets.AddCategoryAsync(year, "Utilities", home, cancellation)).Value.Id;
        Guid payer = (await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: $"Anna {Guid.NewGuid():N}")).Id.Value;

        Guid groceries = (await lines.AddLineAsync(
            year,
            new AddLineRequest(food, "Groceries", LineDirection.Expense, LineType.Variable, [new PayerDto(payer, 100)], new BeneficiaryDto(Household: true)),
            cancellation)).Value.Id;
        Guid water = (await lines.AddLineAsync(
            year,
            new AddLineRequest(utilities, "Water", LineDirection.Expense, LineType.Variable, [new PayerDto(payer, 100)], new BeneficiaryDto(Household: true)),
            cancellation)).Value.Id;

        return (groceries, water);
    }
}

using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// A line's percentage on the budget page: the Adjust panel's action and form, the category's form and the grid, against
/// a real PostgreSQL database. The current month is July, and the household has a payslip whose gross is R40 000.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetAdjustPercentagePageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheAdjustPanelOffersAPercentageToANormalLineAndNotToAnEventLine()
    {
        await using Household household = await HouseholdAsync();

        IHtmlDocument normal = await (await household.Client.HtmxAsync(HttpMethod.Get, household.PanelUrl(household.Giving))).DocumentAsync();
        IHtmlDocument eventLine = await (await household.Client.HtmxAsync(HttpMethod.Get, household.PanelUrl(household.Service))).DocumentAsync();

        ItShouldOfferTheActionToTheNormalLine();
        ItShouldNotOfferItToTheEventLine();

        void ItShouldOfferTheActionToTheNormalLine()
        {
            IElement action = normal.ByTestId("adjust-action-percentage");
            action.TextContent.Trim().ShouldBe("As a percentage of another line");
            action.GetAttribute("hx-get").ShouldBe($"/budgets/{household.Year}/lines/{household.Giving}/adjust/percentage");
        }

        void ItShouldNotOfferItToTheEventLine() =>
            eventLine.FindByTestId("adjust-action-percentage").ShouldBeNull();
    }

    [Test]
    public async Task APercentageLinesPanelOffersOnlyItsPercentageOneMonthWhoPaysAndRentalShare()
    {
        await using Household household = await HouseholdAsync();
        await household.FollowAsync(household.Giving, 10m, baseLine: household.Rent);

        IHtmlDocument panel = await (await household.Client.HtmxAsync(HttpMethod.Get, household.PanelUrl(household.Giving))).DocumentAsync();

        string[] keys = [.. panel.QuerySelectorAll("[data-testid^='adjust-action-']").Select(e => e.GetAttribute("data-testid")!["adjust-action-".Length..])];
        keys.ShouldBe(["percentage", "one-month", "payers", "triggered-payers", "rental-share", "triggered-rental-share"]);
        panel.ByTestId("adjust-action-percentage").TextContent.Trim().ShouldBe("Its percentage");
    }

    [Test]
    public async Task TheFormListsEachPayslipsGrossFirstThenOtherLinesWithoutTheLineItselfOrALineThatFollowsIt()
    {
        await using Household household = await HouseholdAsync();
        await household.FollowAsync(household.Bonus, 5m, baseLine: household.Giving);

        IHtmlDocument form = await (await household.Client.HtmxAsync(HttpMethod.Get, household.FormUrl(household.Giving))).DocumentAsync();
        IHtmlSelectElement choice = (IHtmlSelectElement)form.ByTestId("adjust-percentage-base");

        ItShouldListThePayslipsGrossFirst();
        ItShouldListTheOtherLinesByCategory();
        ItShouldLeaveOutTheLineAndItsFollowers();

        void ItShouldListThePayslipsGrossFirst() =>
            choice.Options.Skip(1).First().TextContent.ShouldBe("Main job gross");

        void ItShouldListTheOtherLinesByCategory() =>
            choice.Options.Select(o => o.TextContent).ShouldContain("Home > Rent");

        void ItShouldLeaveOutTheLineAndItsFollowers()
        {
            choice.Options.Select(o => o.TextContent).ShouldNotContain("Home > Giving");
            choice.Options.Select(o => o.TextContent).ShouldNotContain("Home > Bonus");
        }
    }

    [Test]
    public async Task AskingForTheFormAgainShowsWhatTheLineWouldPlan()
    {
        await using Household household = await HouseholdAsync();

        HttpResponseMessage response = await household.Client.HtmxAsync(
            HttpMethod.Get,
            $"{household.FormUrl(household.Giving)}?refresh=1&rate=10&base=line:{household.Rent}");
        IHtmlDocument form = await response.DocumentAsync();
        PlanLineDto giving = await household.PlanLineAsync(household.Giving);

        ItShouldShowThePreviewAndKeepWhatWasTyped();
        ItShouldSaveNothing();

        void ItShouldShowThePreviewAndKeepWhatWasTyped()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            form.ByTestId("adjust-percentage-preview").TextContent.ShouldBe("From July it plans R 500.00 (10% of Rent), and follows it each month.");
            ((IHtmlInputElement)form.ByTestId("adjust-percentage-rate")).Value.ShouldBe("10");
            ((IHtmlSelectElement)form.ByTestId("adjust-percentage-base")).Value.ShouldBe($"line:{household.Rent}");
        }

        void ItShouldSaveNothing() => giving.Percentage.ShouldBeNull();
    }

    [Test]
    public async Task APayslipsGrossCanBeFollowed()
    {
        await using Household household = await HouseholdAsync();

        IHtmlDocument form = await (await household.Client.HtmxAsync(
            HttpMethod.Get,
            $"{household.FormUrl(household.Giving)}?refresh=1&rate=25&base=payslip:{household.PayslipId}")).DocumentAsync();

        form.ByTestId("adjust-percentage-preview").TextContent.ShouldBe("From July it plans R 10 000.00 (25% of Main job gross), and follows it each month.");
    }

    [Test]
    public async Task ARateAboveOneHundredOrAMissingBaseAnswers422WithTheReasonAndSavesNothing()
    {
        await using Household household = await HouseholdAsync();

        HttpResponseMessage tooHigh = await household.PostAsync(household.Giving, "100.5", $"line:{household.Rent}");
        HttpResponseMessage fiveDecimals = await household.PostAsync(household.Giving, "10.12345", $"line:{household.Rent}");
        HttpResponseMessage notANumber = await household.PostAsync(household.Giving, "lots", $"line:{household.Rent}");
        HttpResponseMessage noBase = await household.PostAsync(household.Giving, "10", string.Empty);
        PlanLineDto giving = await household.PlanLineAsync(household.Giving);

        tooHigh.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await tooHigh.DocumentAsync()).ByTestId("error-adjust-percentage-rate").TextContent.ShouldContain("percentage");
        ((IHtmlInputElement)(await tooHigh.DocumentAsync()).ByTestId("adjust-percentage-rate")).Value.ShouldBe("100.5");
        fiveDecimals.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        notANumber.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await notANumber.DocumentAsync()).ByTestId("error-adjust-percentage-rate").TextContent.ShouldContain("Enter a percentage from 0 to 100");
        noBase.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await noBase.DocumentAsync()).ByTestId("error-adjust-percentage-base").TextContent.ShouldContain("Choose");
        giving.Percentage.ShouldBeNull();
    }

    [Test]
    public async Task AValidPostSetsThePercentageAndAnswersToastCloseAndBudgetChanged()
    {
        await using Household household = await HouseholdAsync();

        HttpResponseMessage saved = await household.PostAsync(household.Giving, "10", $"line:{household.Rent}");
        PlanLineDto giving = await household.PlanLineAsync(household.Giving);
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        ItShouldAnswerToastCloseAndBudgetChanged();
        ItShouldPlanTenPercentOfTheBaseFromTheCurrentMonth();

        void ItShouldAnswerToastCloseAndBudgetChanged()
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Giving is now 10% of Rent.");
            triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
            triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }

        void ItShouldPlanTenPercentOfTheBaseFromTheCurrentMonth()
        {
            giving.Percentage.ShouldNotBeNull().Rate.ShouldBe(10m);
            giving.Months[5].ShouldBe(0m); // June is frozen
            giving.Months[6].ShouldBe(500m);
            giving.Months[11].ShouldBe(500m);
        }
    }

    [Test]
    public async Task APostForAnEventLineOrACycleAnswers422WithTheDomainsReason()
    {
        await using Household household = await HouseholdAsync();
        await household.FollowAsync(household.Rent, 10m, baseLine: household.Giving);

        HttpResponseMessage eventLine = await household.PostAsync(household.Service, "10", $"line:{household.Giving}");
        HttpResponseMessage cycle = await household.PostAsync(household.Giving, "10", $"line:{household.Rent}");

        eventLine.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await eventLine.DocumentAsync()).ByTestId("budget-adjust-form-error").TextContent.ShouldNotBeNullOrWhiteSpace();
        cycle.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await cycle.DocumentAsync()).ByTestId("budget-adjust-form-error").TextContent.ShouldContain("Giving");
    }

    [Test]
    public async Task APercentageLinesFormIsFilledInAndNamesWhatItFollows()
    {
        await using Household household = await HouseholdAsync();
        await household.FollowAsync(household.Giving, 32.8002m, basePayslip: household.PayslipId);

        IHtmlDocument form = await (await household.Client.HtmxAsync(HttpMethod.Get, household.FormUrl(household.Giving))).DocumentAsync();

        form.ByTestId("adjust-percentage-current-text").TextContent.ShouldBe("32.8002% of Main job gross");
        ((IHtmlInputElement)form.ByTestId("adjust-percentage-rate")).Value.ShouldBe("32.8002");
        ((IHtmlSelectElement)form.ByTestId("adjust-percentage-base")).Value.ShouldBe($"payslip:{household.PayslipId}");
        form.ByTestId("adjust-percentage-clear").GetAttribute("hx-delete").ShouldBe(household.FormUrl(household.Giving));
    }

    [Test]
    public async Task ClearingAnswersToastAndBudgetChangedAndThePanelOffersTypedAmountsAgain()
    {
        await using Household household = await HouseholdAsync();
        await household.FollowAsync(household.Giving, 10m, baseLine: household.Rent);

        HttpResponseMessage cleared = await household.Client.HtmxAsync(HttpMethod.Delete, household.FormUrl(household.Giving));
        IHtmlDocument panel = await (await household.Client.HtmxAsync(HttpMethod.Get, household.PanelUrl(household.Giving))).DocumentAsync();
        PlanLineDto giving = await household.PlanLineAsync(household.Giving);
        using JsonDocument triggers = JsonDocument.Parse(cleared.Triggers());

        ItShouldAnswerToastAndBudgetChanged();
        ItShouldKeepWhatItPlannedAsTypedAmounts();
        ItShouldOfferTypedAmountsAgain();

        void ItShouldAnswerToastAndBudgetChanged()
        {
            cleared.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldContain("no longer follows another line");
            triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
            triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }

        void ItShouldKeepWhatItPlannedAsTypedAmounts()
        {
            giving.Percentage.ShouldBeNull();
            giving.Months[6].ShouldBe(500m);
        }

        void ItShouldOfferTypedAmountsAgain() =>
            panel.FindByTestId("adjust-action-from-month").ShouldNotBeNull();
    }

    [Test]
    public async Task TheCategorysFormShowsAPercentageLineReadOnlyWithWhatItFollows()
    {
        await using Household household = await HouseholdAsync();
        await household.FollowAsync(household.Giving, 10m, baseLine: household.Rent);

        IHtmlDocument page = await (await household.Client.GetAsync($"/budgets?year={household.Year}&edit={household.Category}&open=all&from=8", Cancellation)).DocumentAsync();
        IElement form = page.ByTestId("budget-plan-form");

        form.QuerySelectorAll("input[name=lineId]").Select(i => i.GetAttribute("value")).ShouldNotContain(household.Giving.ToString());
        form.TextContent.ShouldContain("10% of Rent");
    }

    [Test]
    public async Task TheGridMarksEachWorkedOutMonthWithAPAndSaysWhatItFollows()
    {
        await using Household household = await HouseholdAsync();
        await household.FollowAsync(household.Giving, 10m, baseLine: household.Rent);

        IHtmlDocument page = await (await household.Client.GetAsync($"/budgets?year={household.Year}&open=all", Cancellation)).DocumentAsync();
        IElement[] marks = [.. page.QuerySelectorAll("[data-testid='budget-line-layers']").Where(e => e.TextContent.Contains('P'))];
        IElement[] details = [.. page.QuerySelectorAll("[data-testid='budget-line-layers-description']").Where(e => e.TextContent.Contains("Percentage:"))];

        marks.Length.ShouldBe(6); // July to December
        marks.ShouldAllBe(e => e.GetAttribute("title") == "Percentage: 10% of Rent");
        details.Length.ShouldBe(6);
        details[0].TextContent.ShouldContain("Percentage: 10% of Rent");
    }

    [Test]
    public async Task TheKeyExplainsThePLetter()
    {
        await using Household household = await HouseholdAsync();

        IHtmlDocument page = await (await household.Client.GetAsync($"/budgets?year={household.Year}&panel=key&open=all", Cancellation)).DocumentAsync();

        page.ByTestId("budget-key").QuerySelectorAll("[data-testid='budget-key-letter']").Select(e => e.TextContent.Trim()).ShouldContain("P");
    }

    [Test]
    public async Task RemovingALineThatOthersFollowAnswersAnErrorToastNamingThem()
    {
        await using Household household = await HouseholdAsync();
        await household.FollowAsync(household.Giving, 10m, baseLine: household.Rent);

        HttpResponseMessage removed = await household.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{household.Year}/lines/{household.Rent}");
        PlanDto plan = (await household.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{household.Year}/plan", Cancellation))!;
        using JsonDocument triggers = JsonDocument.Parse(removed.Triggers());

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Giving follows Rent. Change or clear its percentage first.");
        plan.Categories.SelectMany(c => c.Lines).Select(l => l.Name).ShouldContain("Rent");
    }

    [Test]
    public async Task APercentageOfAMissingLineClosesThePanelWithAnErrorToast()
    {
        await using Household household = await HouseholdAsync();

        HttpResponseMessage response = await household.Client.HtmxAsync(HttpMethod.Get, household.FormUrl(Guid.NewGuid()));
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
    }

    private async Task<Household> HouseholdAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Percentage Member");

        Household household = new(factory, client, year, member);
        await household.SetUpAsync();
        return household;
    }

    // A budget with a "Home" category of Giving, Bonus, Rent and an event line, and a payslip of R40 000 gross, all planned from July
    private sealed class Household(PostgresTestWebApplicationFactory factory, HttpClient client, int year, User member) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public Guid Category { get; private set; }

        public Guid Giving { get; private set; }

        public Guid Bonus { get; private set; }

        public Guid Rent { get; private set; }

        public Guid Service { get; private set; }

        public Guid PayslipId { get; private set; }

        public string PanelUrl(Guid lineId) => $"/budgets/{year}/lines/{lineId}/adjust";

        public string FormUrl(Guid lineId) => $"/budgets/{year}/lines/{lineId}/adjust/percentage";

        public async Task SetUpAsync()
        {
            Category = (await PostAsync<CategoryDto>($"/api/budgets/{year}/categories", new AddCategoryRequest("Home", null))).Id;
            Giving = await AddLineAsync("Giving", LineDirection.Expense, LineType.Fixed);
            Bonus = await AddLineAsync("Bonus", LineDirection.Expense, LineType.Fixed);
            Rent = await AddLineAsync("Rent", LineDirection.Expense, LineType.Fixed);
            Service = await AddLineAsync("Service", LineDirection.Expense, LineType.Event);

            PayslipDto payslip = await PostAsync<PayslipDto>($"/api/budgets/{year}/payslips", new CreatePayslipRequest(member.Id.Value, "Main job"));
            PayslipId = payslip.Id;
            LineDto salary = await PostAsync<LineDto>(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(payslip.NetPay.CategoryId, "Salary", LineDirection.Income, LineType.Fixed, null, null, PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning));

            (await client.PostAsJsonAsync(
                $"/api/budgets/{year}/commits",
                new CommitRequest(7, [new LineAmountDto(Rent, 5_000m), new LineAmountDto(salary.Id, 40_000m)]),
                Cancellation)).EnsureSuccessStatusCode();
        }

        // Makes a line follow a base through the API, as Claude would
        public async Task FollowAsync(Guid lineId, decimal rate, Guid? baseLine = null, Guid? basePayslip = null)
        {
            string target = basePayslip is { } payslip ? $"\"basePayslipId\": \"{payslip}\"" : $"\"baseLineId\": \"{baseLine}\"";
            HttpResponseMessage response = await client.PatchAsync(
                $"/api/budgets/{year}/lines/{lineId}",
                new StringContent($$$"""{"percentage": {"rate": {{{rate.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}, {{{target}}}}}""", System.Text.Encoding.UTF8, "application/json"),
                Cancellation);
            response.EnsureSuccessStatusCode();
        }

        public Task<HttpResponseMessage> PostAsync(Guid lineId, string rate, string @base) =>
            client.HtmxAsync(HttpMethod.Post, FormUrl(lineId), [new("rate", rate), new("base", @base)]);

        public async Task<PlanLineDto> PlanLineAsync(Guid lineId)
        {
            PlanDto plan = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;
            return plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId);
        }

        private async Task<Guid> AddLineAsync(string name, LineDirection direction, LineType lineType) =>
            (await PostAsync<LineDto>(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(Category, name, direction, lineType, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)))).Id;

        private async Task<T> PostAsync<T>(string url, object body)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(url, body, Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<T>(Cancellation))!;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

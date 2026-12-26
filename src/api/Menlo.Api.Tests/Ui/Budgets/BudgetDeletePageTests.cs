using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// Deleting a year's budget from the Year tools, against a real PostgreSQL database. Unless a test says otherwise, it is
/// January of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetDeletePageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheYearToolsOfferToDeleteTheBudget()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=year", Cancellation)).DocumentAsync();

        page.ByTestId("budget-delete-open").TextContent.Trim().ShouldBe($"Delete the {setup.Year} budget");
        page.ByTestId("budget-delete-open").GetAttribute("hx-get").ShouldBe(setup.Url);
    }

    [Test]
    public async Task ThePanelNamesTheYearAndWhatGoesAndWhatStays()
    {
        await using Setup setup = await SetupAsync();
        await setup.PostAsync("payslips", new CreatePayslipRequest(setup.Member, "Main job"));
        await setup.PostAsync("triggers", new AddTriggerRequest("New job", 6));
        await setup.PostAsync("triggers", new AddTriggerRequest("New school", 7));

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.Url)).DocumentAsync();

        panel.ByTestId("budget-delete-title").TextContent.Trim().ShouldBe($"Delete the {setup.Year} budget");
        // The payslip brought its net pay line and the Payslips category
        panel.ByTestId("budget-delete-loses").TextContent.Trim().ShouldBe(
            $"The {setup.Year} budget goes for good, with its 2 categories, 2 lines, 1 payslip and 2 triggers. This can't be undone.");
        panel.ByTestId("budget-delete-keeps").TextContent.ShouldContain("Beneficiary tags and rental units stay");
        panel.ByTestId("budget-delete-form").GetAttribute("hx-post").ShouldBe(setup.Url);
        panel.ByTestId("budget-delete-form").TextContent.ShouldContain($"Type {setup.Year} to confirm");
    }

    [Test]
    public async Task TypingTheYearDeletesTheBudgetAndTheYearCanBeCreatedAgain()
    {
        await using Setup setup = await SetupAsync();
        BeneficiaryTagDto tag = await setup.PostToAsync<BeneficiaryTagDto>("/api/beneficiary-tags", new BeneficiaryTagRequest($"Child {Guid.NewGuid():N}"));
        RentalUnitDto unit = await setup.PostToAsync<RentalUnitDto>("/api/rental-units", new CreateRentalUnitRequest($"Cottage {Guid.NewGuid():N}"));

        HttpResponseMessage response = await setup.ConfirmAsync($" {setup.Year} ");
        HttpResponseMessage gone = await setup.Client.GetAsync($"/api/budgets/{setup.Year}", Cancellation);
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}", Cancellation)).DocumentAsync();
        HttpResponseMessage again = await setup.Client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(setup.Year), Cancellation);

        ItShouldGoToTheYearsPageWithAMessage();
        ItShouldHaveDeletedTheBudget();
        ItShouldOfferToCreateTheYear();
        await ItShouldKeepTheTagAndTheRentalUnit();

        void ItShouldGoToTheYearsPageWithAMessage()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            using JsonDocument location = JsonDocument.Parse(response.Headers.GetValues("HX-Location").Single());
            location.RootElement.GetProperty("path").GetString().ShouldBe(new BudgetQuery(setup.Year).Url());
            page.DocumentElement.TextContent.ShouldContain($"The {setup.Year} budget is deleted.");
        }

        void ItShouldHaveDeletedTheBudget() => gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        void ItShouldOfferToCreateTheYear()
        {
            page.FindByTestId("budget-create-offer").ShouldNotBeNull();
            again.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        async Task ItShouldKeepTheTagAndTheRentalUnit()
        {
            (await setup.Client.GetAsync($"/api/beneficiary-tags/{tag.Id}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await setup.Client.GetAsync($"/api/rental-units/{unit.Id}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    [Test]
    public async Task ACopiedYearIsDeletedAndCopiedAgainAndTheYearBeforeIsUnchanged()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using Setup setup = await SetupAsync(year);
        (await setup.Client.PostAsync($"/api/budgets/{year}/copy", null, Cancellation)).EnsureSuccessStatusCode();
        string before = await setup.Client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{year + 1}/delete", [new("confirmYear", $"{year + 1}")]);
        string after = await setup.Client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);
        HttpResponseMessage copied = await setup.Client.PostAsync($"/api/budgets/{year}/copy", null, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        after.ShouldBe(before);
        copied.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Test]
    [Arguments("")]
    [Arguments("2")]
    [Arguments("yes")]
    public async Task AnythingButTheYearIsRefusedOnTheFieldAndNothingChanges(string typed)
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.ConfirmAsync(typed);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-budget-delete-year").TextContent.ShouldBe($"Type {setup.Year} to delete this budget.");
        ((IHtmlInputElement)form.ByTestId("budget-delete-year")).Value.ShouldBe(typed);
        await setup.ShouldStillExistAsync();
    }

    [Test]
    public async Task ABudgetWithAPaymentSaysWhyItCannotBeDeleted()
    {
        await using Setup setup = await SetupAsync();
        await setup.PostAsync(
            "payments",
            new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(setup.Year, 1, 5), 120m, setup.Member, null, [new PaymentSplitRequest(setup.Line, null, 120m)]));

        await ItShouldBeRefusedAsync(setup, $"The {setup.Year} budget has payments, so it can't be deleted.");
    }

    [Test]
    public async Task ABudgetWhoseYearHasStartedSaysWhyItCannotBeDeleted()
    {
        await using Setup setup = await SetupAsync(month: 2);

        await ItShouldBeRefusedAsync(setup, $"{setup.Year} has started, so its months are frozen and the budget can't be deleted.");
    }

    [Test]
    public async Task ABudgetIsNotDeletedWhileAProposalIsWorkedOn()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto proposal = await setup.PostToAsync<ProposalDto>($"/api/budgets/{setup.Year}/proposals", new CreateProposalRequest("Move in June"));
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{proposal.Id}/work")).EnsureSuccessStatusCode();

        await ItShouldBeRefusedAsync(setup, "Deleting a budget can't go into a proposal. Stop working on Move in June first.");
    }

    [Test]
    public async Task ADeleteAfterTheProposalWorkedOnHasGoneIsAskedForAgain()
    {
        await using Setup setup = await SetupAsync();
        foreach (HttpMethod method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            ProposalDto proposal = await setup.PostToAsync<ProposalDto>($"/api/budgets/{setup.Year}/proposals", new CreateProposalRequest("Move in June"));
            (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{proposal.Id}/work")).EnsureSuccessStatusCode();
            (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/proposals/{proposal.Id}", Cancellation)).EnsureSuccessStatusCode();

            HttpResponseMessage response = await setup.Client.HtmxAsync(method, setup.Url, method == HttpMethod.Post ? [new("confirmYear", $"{setup.Year}")] : null);

            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            response.Triggers().ShouldContain("nothing was saved");
        }

        await setup.ShouldStillExistAsync();
    }

    [Test]
    public async Task AYearWithNoBudgetClosesThePanelWithAnErrorToast()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{TestYears.Next()}/delete";

        foreach (HttpResponseMessage response in new[]
        {
            await setup.Client.HtmxAsync(HttpMethod.Get, url),
            await setup.Client.HtmxAsync(HttpMethod.Post, url, [new("confirmYear", "2027")])
        })
        {
            using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
            triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
            triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }
    }

    [Test]
    [Arguments(0, 0, "The 2027 budget is empty. Deleting it can't be undone.")]
    [Arguments(1, 0, "The 2027 budget goes for good, with its 1 category. This can't be undone.")]
    [Arguments(3, 1, "The 2027 budget goes for good, with its 3 categories and 1 proposal. This can't be undone.")]
    public void ThePanelLeavesOutWhatTheBudgetHasNoneOf(int categories, int proposals, string loses) =>
        BudgetDeleteFormModel.For(new BudgetDeletionDto(2027, categories, 0, 0, 0, proposals, null), null).Loses.ShouldBe(loses);

    private static async Task ItShouldBeRefusedAsync(Setup setup, string reason)
    {
        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.Url)).DocumentAsync();
        HttpResponseMessage response = await setup.ConfirmAsync($"{setup.Year}");
        IHtmlDocument answer = await response.DocumentAsync();

        panel.ByTestId("budget-delete-refused").TextContent.Trim().ShouldBe(reason);
        panel.FindByTestId("budget-delete-form").ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        answer.ByTestId("budget-delete-refused").TextContent.Trim().ShouldBe(reason);
        await setup.ShouldStillExistAsync();
    }

    // A budget with a category, Home, and a line in it, Water
    private async Task<Setup> SetupAsync(int? forYear = null, int month = 1)
    {
        int year = forYear ?? TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, month, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Delete Page Member");
        Setup setup = new(factory, client, year, member.Id.Value);
        await setup.PostToAsync<BudgetDto>("/api/budgets", new CreateBudgetRequest(year));
        CategoryDto home = await setup.PostToAsync<CategoryDto>($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"));
        setup.Line = (await setup.PostToAsync<LineDto>(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)))).Id;
        return setup;
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year, Guid member) : IAsyncDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public HttpClient Client => client;

        public int Year => year;

        public Guid Member => member;

        public Guid Line { get; set; }

        public string Url => $"/budgets/{year}/delete";

        public Task<HttpResponseMessage> ConfirmAsync(string typed) => client.HtmxAsync(HttpMethod.Post, Url, [new("confirmYear", typed)]);

        public async Task PostAsync(string path, object body) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/{path}", body, Cancellation)).EnsureSuccessStatusCode();

        public async Task<T> PostToAsync<T>(string url, object body) where T : class
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(url, body, Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<T>(Json, Cancellation)).ShouldNotBeNull();
        }

        public async Task ShouldStillExistAsync() =>
            (await client.GetAsync($"/api/budgets/{year}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.OK);

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

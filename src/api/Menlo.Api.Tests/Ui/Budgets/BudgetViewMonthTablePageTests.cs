using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The month table in the Household, member and rental unit views, against a real PostgreSQL database, with the current
/// month pinned to May: a month in the strip opens that view's table in place of the grid, previewing the proposals the
/// grid does.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetViewMonthTablePageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMembersMonthShowsTheirShareOfEachLineTheyPayAndWhatTheyPaid()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(setup.Anna, 5, setup.Water, 200m);

        IHtmlDocument anna = await setup.PageAsync($"&view={setup.Anna.Id.Value}&month=5");
        IHtmlDocument ben = await setup.PageAsync($"&view={setup.Ben.Id.Value}&month=5");

        anna.FindByTestId("budget-grid").ShouldBeNull();
        anna.ByTestId("budget-month-table-title").TextContent.ShouldStartWith("May, ");
        Plain(Line(anna, "Water").ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 150.00");
        Plain(Line(anna, "Water").ByTestId("budget-month-actual").TextContent).ShouldContain("R 200.00");
        Plain(Line(anna, "Rates").ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 1 000.00");
        Plain(Line(ben, "Water").ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 150.00");
        Plain(Line(ben, "Water").ByTestId("budget-month-actual").TextContent).ShouldContain("R 0.00");
        ben.QuerySelectorAll("[data-testid='budget-month-line']").Length.ShouldBe(1);
    }

    [Test]
    public async Task TheMonthsTileClosesTheMembersTableAndKeepsTheView()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync($"&view={setup.Anna.Id.Value}&month=6");
        IElement open = page.QuerySelectorAll("[data-testid='budget-month-link']").Single(link => link.GetAttribute("data-open") == "true");
        string closed = open.GetAttribute("href")!;
        IHtmlDocument grid = await (await setup.Client.GetAsync(closed, Cancellation)).DocumentAsync();

        closed.ShouldContain($"view={setup.Anna.Id.Value}");
        closed.ShouldNotContain("month=");
        grid.FindByTestId("budget-month-table").ShouldBeNull();
        grid.ByTestId("budget-grid").ShouldNotBeNull();
    }

    [Test]
    public async Task AWhoPaysChangeSplitsEachPayersShareFromItsMonthWithTheStoredShareStruckThrough()
    {
        await using Setup setup = await SetupAsync();
        Guid proposal = await setup.SwitchOnWhoPaysAsync(setup.Water, 6, setup.Ben);

        IHtmlDocument anna = await setup.PageAsync($"&view={setup.Anna.Id.Value}&month=6");
        IHtmlDocument ben = await setup.PageAsync($"&view={setup.Ben.Id.Value}&month=6");
        IHtmlDocument household = await setup.PageAsync("&view=household&month=6");
        IHtmlDocument may = await setup.PageAsync($"&view={setup.Anna.Id.Value}&month=5");

        Plain(Line(anna, "Water").ByTestId("budget-month-planned").TextContent).ShouldContain("R 0.00");
        Plain(Line(anna, "Water").ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 150.00");
        Plain(Line(ben, "Water").ByTestId("budget-month-planned").TextContent).ShouldContain("R 300.00");
        Plain(Line(ben, "Water").ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 150.00");
        Line(household, "Water").FindByTestId("budget-month-planned-was").ShouldBeNull();
        Plain(Line(household, "Water").ByTestId("budget-month-planned").TextContent).ShouldContain("R 300.00");
        may.FindByTestId("budget-month-planned-was").ShouldBeNull();
        proposal.ShouldNotBe(Guid.Empty);
    }

    [Test]
    public async Task TheHouseholdMonthPreviewsAnAmountChangeWithTheStoredPlanStruckThrough()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAmountAsync(setup.Rates, 6, 1_500m);

        IHtmlDocument household = await setup.PageAsync("&view=household&month=6");
        IHtmlDocument member = await setup.PageAsync($"&view={setup.Anna.Id.Value}&month=6");

        Plain(Line(household, "Rates").ByTestId("budget-month-planned").TextContent).ShouldContain("R 1 500.00");
        Plain(Line(household, "Rates").ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 1 000.00");
        Plain(Line(member, "Rates").ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 1 000.00");
        Plain(member.ByTestId("budget-month-net").ByTestId("budget-month-planned-was").TextContent).ShouldStartWith("Was");
    }

    [Test]
    public async Task AFrozenMonthInAViewShowsOnlyStoredFigures()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAmountAsync(setup.Rates, 6, 1_500m);

        IHtmlDocument page = await setup.PageAsync($"&view={setup.Anna.Id.Value}&month=3");

        page.ByTestId("budget-month-table").ShouldNotBeNull();
        page.FindByTestId("budget-month-planned-was").ShouldBeNull();
        page.FindByTestId("budget-month-ytd-was").ShouldBeNull();
    }

    [Test]
    public async Task AViewsMonthShowsTheStoredPlanOnlyWhenNothingIsSwitchedOnOrWorkedOn()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAmountProposalAsync(setup.Rates, 6, 1_500m);

        foreach (string view in new[] { "household", setup.Anna.Id.Value.ToString(), $"rental:{setup.Unit}" })
        {
            IHtmlDocument page = await setup.PageAsync($"&view={view}&month=6");

            page.ByTestId("budget-month-table").ShouldNotBeNull();
            page.FindByTestId("budget-month-planned-was").ShouldBeNull();
            page.FindByTestId("budget-month-ytd-was").ShouldBeNull();
            page.FindByTestId("budget-month-proposed").ShouldBeNull();
        }
    }

    [Test]
    public async Task ARentalUnitsMonthShowsItsIncomeAndItsShareOfTheCostsWithTheProfitAsTheNet()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync($"&view=rental:{setup.Unit}&month=6");

        page.FindByTestId("budget-grid").ShouldBeNull();
        Plain(Line(page, "Utility recovery").ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 1 500.00");
        Plain(Line(page, "Water").ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 90.00");
        page.QuerySelectorAll("[data-testid='budget-month-line']").Length.ShouldBe(2);
        Plain(page.ByTestId("budget-month-net").ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 1 410.00");
    }

    [Test]
    public async Task ARentalUnitsMonthPreviewsAChangeToALineItShares()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAmountAsync(setup.Water, 6, 400m);

        IHtmlDocument page = await setup.PageAsync($"&view=rental:{setup.Unit}&month=6");

        Plain(Line(page, "Water").ByTestId("budget-month-planned").TextContent).ShouldContain("R 120.00");
        Plain(Line(page, "Water").ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 90.00");
        Plain(page.ByTestId("budget-month-net").ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 1 410.00");
    }

    private static string Plain(string text) => string.Join(' ', text.Replace(' ', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IElement Line(IParentNode page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-month-line']")
            .Single(row => row.ByTestId("budget-month-name").TextContent.Trim() == name);

    // Anna and Ben share Water 50/50 (300.00 from May); Anna pays Rates (1 000.00 from May); the flat recovers 1 500.00 a
    // month and takes 30% of Water from May. The current month is May.
    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        category.EnsureSuccessStatusCode();
        Guid home = (await category.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation))!.Id;
        User anna = await UserApiTestData.ProvisionUserAsync(factory.Services, externalId: $"external-{Guid.NewGuid():N}", email: $"anna-{Guid.NewGuid():N}@menlo.app", displayName: "View Month Anna");
        User ben = await UserApiTestData.ProvisionUserAsync(factory.Services, externalId: $"external-{Guid.NewGuid():N}", email: $"ben-{Guid.NewGuid():N}@menlo.app", displayName: "View Month Ben");
        HttpResponseMessage unitResponse = await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest($"Unit {Guid.NewGuid():N}"), Cancellation);
        unitResponse.EnsureSuccessStatusCode();
        Guid unit = (await unitResponse.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation))!.Id;

        async Task<Guid> LineAsync(string name, LineDirection direction, PayerDto[] payers, Guid? rentalUnit = null)
        {
            HttpResponseMessage line = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(home, name, direction, LineType.Fixed, payers, new BeneficiaryDto(Household: true), RentalUnitId: rentalUnit),
                Cancellation);
            line.EnsureSuccessStatusCode();
            return (await line.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation))!.Id;
        }

        Guid water = await LineAsync("Water", LineDirection.Expense, [new PayerDto(anna.Id.Value, 50), new PayerDto(ben.Id.Value, 50)]);
        Guid rates = await LineAsync("Rates", LineDirection.Expense, [new PayerDto(anna.Id.Value, 100)]);
        Guid recovery = await LineAsync("Utility recovery", LineDirection.Income, [new PayerDto(anna.Id.Value, 100)], unit);
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(5, [new LineAmountDto(water, 300m), new LineAmountDto(rates, 1_000m), new LineAmountDto(recovery, 1_500m)]),
            Cancellation)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{water}/rental-shares", new RentalShareRequest(unit, 30m, 5), Cancellation)).EnsureSuccessStatusCode();

        return new Setup(factory, client, year, anna, ben, unit, water, rates);
    }

    private sealed class Setup(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year,
        User anna,
        User ben,
        Guid unit,
        Guid water,
        Guid rates) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public User Anna => anna;

        public User Ben => ben;

        public Guid Unit => unit;

        public Guid Water => water;

        public Guid Rates => rates;

        public async Task<IHtmlDocument> PageAsync(string query) =>
            await (await client.GetAsync($"/budgets?year={year}{query}&open=all", Cancellation)).DocumentAsync();

        public async Task RecordAsync(User member, int month, Guid line, decimal amount)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
            Payment payment = Payment.Record(budget, new NewPayment(
                PaymentKind.ExpensePayment,
                new DateOnly(year, month, 14),
                Money.Create(amount, "ZAR").Value,
                member.Id,
                null,
                [new NewPaymentSplit(new LineId(line), null, Money.Create(amount, "ZAR").Value)])).Value;
            context.Payments.Add(payment);
            await context.SaveChangesAsync(Cancellation);
        }

        public async Task<Guid> AddAmountProposalAsync(Guid line, int month, decimal amount)
        {
            Guid id = await AddProposalAsync();
            await StageAsync(id, new StageProposalChangeRequest(ProposalChangeKind.DatedChange, line, month, amount));
            return id;
        }

        public async Task SwitchOnAmountAsync(Guid line, int month, decimal amount) =>
            (await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/proposals/{await AddAmountProposalAsync(line, month, amount)}/on")).EnsureSuccessStatusCode();

        public async Task<Guid> SwitchOnWhoPaysAsync(Guid line, int month, User payer)
        {
            Guid id = await AddProposalAsync();
            await StageAsync(id, new StageProposalChangeRequest(ProposalChangeKind.PayersChange, line, month, 0m, Payers: [new PayerDto(payer.Id.Value, 100)]));
            (await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/proposals/{id}/on")).EnsureSuccessStatusCode();
            return id;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }

        private async Task<Guid> AddProposalAsync()
        {
            HttpResponseMessage created = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest($"Proposal {Guid.NewGuid():N}"), Cancellation);
            created.EnsureSuccessStatusCode();
            return (await created.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation))!.Id;
        }

        private async Task StageAsync(Guid proposal, StageProposalChangeRequest request) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/proposals/{proposal}/changes", request, Json, Cancellation)).EnsureSuccessStatusCode();
    }
}

using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The rental units in the Year tools, "Rental share from a month" in a line's Adjust panel, and utility recovery in
/// the line form, against a real PostgreSQL database. The current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetRentalPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheYearToolsListTheRentalUnitsAndOfferTheFormThatAddsOne()
    {
        await using Setup setup = await SetupAsync();
        string name = await setup.AddUnitAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=year&open=all", Cancellation)).DocumentAsync();

        IElement units = page.ByTestId("budget-rental-units");
        units.QuerySelectorAll("[data-testid='budget-rental-unit-name']").Select(e => e.TextContent.Trim()).ShouldContain(name);
        IElement form = units.ByTestId("budget-rental-unit-add-form");
        form.GetAttribute("hx-post").ShouldBe("/budgets/rental-units");
        form.ByTestId("budget-rental-unit-name-input").ShouldNotBeNull();
    }

    [Test]
    public async Task TheRentalUnitsAreNotReadWhileTheYearToolsAreClosed()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-rental-units").ShouldBeNull();
    }

    [Test]
    public async Task AMemberAddsARentalUnitAndTheFrameReloads()
    {
        await using Setup setup = await SetupAsync();
        string name = $"Garden flat {Guid.NewGuid():N}";

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, "/budgets/rental-units", [new("name", name)]);
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe($"Added {name}.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        (await setup.UnitsAsync()).Select(u => u.Name).ShouldContain(name);
    }

    [Test]
    public async Task ABlankRentalUnitNameIsRefusedAndTheFormKeepsWhatWasTyped()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, "/budgets/rental-units", [new("name", "   ")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-rental-unit-add-form").TextContent.ShouldContain("name");
        form.ByTestId("budget-rental-unit-name-input").GetAttribute("aria-invalid").ShouldBe("true");
    }

    [Test]
    public async Task ARentalUnitsRenameFormSwapsItsRowAndCancelBringsTheRowBack()
    {
        await using Setup setup = await SetupAsync();
        (Guid id, string name) = await setup.AddUnitWithIdAsync();

        IHtmlDocument edit = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/rental-units/{id}/edit")).DocumentAsync();
        IHtmlDocument row = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/rental-units/{id}")).DocumentAsync();

        edit.ByTestId("budget-rental-unit-edit-form").GetAttribute("hx-put").ShouldBe($"/budgets/rental-units/{id}");
        ((IHtmlInputElement)edit.ByTestId("budget-rental-unit-edit-name")).Value.ShouldBe(name);
        edit.ByTestId("budget-rental-unit-edit-cancel").GetAttribute("hx-get").ShouldBe($"/budgets/rental-units/{id}");
        row.ByTestId("budget-rental-unit-name").TextContent.Trim().ShouldBe(name);
        row.ByTestId("budget-rental-unit-edit").GetAttribute("hx-get").ShouldBe($"/budgets/rental-units/{id}/edit");
    }

    [Test]
    public async Task AMemberRenamesARentalUnit()
    {
        await using Setup setup = await SetupAsync();
        (Guid id, _) = await setup.AddUnitWithIdAsync();
        string renamed = $"Cottage {Guid.NewGuid():N}";

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Put, $"/budgets/rental-units/{id}", [new("name", renamed)]);
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe($"Saved {renamed}.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        (await setup.UnitsAsync()).Single(u => u.Id == id).Name.ShouldBe(renamed);
    }

    [Test]
    public async Task ABlankRenameIsRefusedAndTheUnitKeepsItsName()
    {
        await using Setup setup = await SetupAsync();
        (Guid id, string name) = await setup.AddUnitWithIdAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Put, $"/budgets/rental-units/{id}", [new("name", "")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-rental-unit-edit-form").ShouldNotBeNull();
        form.ByTestId("budget-rental-unit-edit-name").GetAttribute("aria-invalid").ShouldBe("true");
        (await setup.UnitsAsync()).Single(u => u.Id == id).Name.ShouldBe(name);
    }

    [Test]
    public async Task AUnitThatHasGoneReloadsTheFrameWithAnErrorToast()
    {
        await using Setup setup = await SetupAsync();
        Guid missing = Guid.NewGuid();

        foreach (HttpResponseMessage response in new[]
        {
            await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/rental-units/{missing}"),
            await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/rental-units/{missing}/edit"),
            await setup.Client.HtmxAsync(HttpMethod.Put, $"/budgets/rental-units/{missing}", [new("name", "Cottage")])
        })
        {
            using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldNotBeNullOrEmpty();
            triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }
    }

    [Test]
    public async Task TheAdjustPanelOffersARentalShareOnAnExpenseLineAndNotOnIncome()
    {
        await using Setup setup = await SetupAsync();
        Guid income = await setup.AddLineAsync("Tenant utilities", LineDirection.Income);

        IHtmlDocument expense = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Expense}/adjust")).DocumentAsync();
        IHtmlDocument recovery = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{income}/adjust")).DocumentAsync();

        expense.ByTestId("adjust-action-rental-share").TextContent.Trim().ShouldBe("Rental share from a month");
        expense.ByTestId("adjust-action-rental-share").GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share");
        recovery.FindByTestId("adjust-action-rental-share").ShouldBeNull();
        expense.ByTestId("adjust-action-triggered-rental-share").TextContent.Trim().ShouldBe("Rental share once something happens");
        recovery.FindByTestId("adjust-action-triggered-rental-share").ShouldBeNull();
        recovery.ByTestId("adjust-action-triggered-payers").TextContent.Trim().ShouldBe("Who pays once something happens");
    }

    [Test]
    public async Task TheRentalShareFormListsTheMonthsAndTheUnits()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, string name) = await setup.AddUnitWithIdAsync();

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share")).DocumentAsync();

        form.ByTestId("budget-adjust-rental-share-form").GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share");
        ((IHtmlSelectElement)form.ByTestId("adjust-rental-month")).Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        ((IHtmlSelectElement)form.ByTestId("adjust-rental-unit")).Options.Select(o => (o.Value, o.Text)).ShouldContain((unit.ToString(), name));
    }

    [Test]
    public async Task AMemberSetsARentalUnitsShareFromAMonthOnwards()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddUnitWithIdAsync();

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share",
            [new("fromMonth", "9"), new("rentalUnitId", unit.ToString()), new("percent", "30")]);
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!.ShouldContain("Saved the rental share of Rates from September");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        LineRentalShareDto share = (await setup.LineAsync(setup.Expense)).RentalShares!.Single(s => s.RentalUnitId == unit);
        (share.FromMonth, share.Percent).ShouldBe((9, 30m));
    }

    [Test]
    public async Task ASharedZeroEndsAUnitsShare()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddUnitWithIdAsync();
        (await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/lines/{setup.Expense}/rental-shares",
            new RentalShareRequest(unit, 25m, 7),
            Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage ended = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share",
            [new("fromMonth", "10"), new("rentalUnitId", unit.ToString()), new("percent", "0")]);

        ended.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await setup.LineAsync(setup.Expense)).RentalShares!.Where(s => s.RentalUnitId == unit).Select(s => (s.FromMonth, s.Percent)).ShouldBe([(7, 25m), (10, 0m)]);
    }

    [Test]
    public void TheFormStartsFromTheShareInEffectInTheFirstOpenMonth()
    {
        Guid unit = Guid.NewGuid();
        LineDto line = new(Guid.NewGuid(), Guid.NewGuid(), "Rates", LineDirection.Expense, LineType.Fixed, [], new BeneficiaryDto(Household: true), false)
        {
            RentalShares = [new LineRentalShareDto(unit, 3, 20m), new LineRentalShareDto(unit, 7, 25m), new LineRentalShareDto(unit, 10, 40m)]
        };

        BudgetAdjustRentalShareFormModel july = BudgetAdjustRentalShareFormModel.For(2026, Shown(line), line, [new RentalUnitDto(unit, "Cottage")], new DateOnly(2026, 7, 1));
        BudgetAdjustRentalShareFormModel typed = BudgetAdjustRentalShareFormModel.For(2026, Shown(line), line, [new RentalUnitDto(unit, "Cottage")], new DateOnly(2026, 7, 1), percent: "55");

        PlanLineDto previewed = Shown(line) with
        {
            RentalShares = [.. Enumerable.Range(1, 12).Select(m => new PlanRentalSharesDto(m, m < 7 ? [] : [new RentalUnitShareDto(unit, 35m)]))]
        };
        BudgetAdjustRentalShareFormModel staged = BudgetAdjustRentalShareFormModel.For(2026, previewed, line, [new RentalUnitDto(unit, "Cottage")], new DateOnly(2026, 7, 1));

        july.Percent.ShouldBe("25");
        staged.Percent.ShouldBe("35");
        typed.Percent.ShouldBe("55");
    }

    [Test]
    public async Task TheFormRefusesWhatIsNotAMonthAUnitOrAPercentageAndKeepsWhatWasTyped()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share",
            [new("fromMonth", "x"), new("rentalUnitId", "nope"), new("percent", "101")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        string text = form.ByTestId("budget-adjust-rental-share-form").TextContent;
        text.ShouldContain("Choose a month from this month to December.");
        text.ShouldContain("Choose the rental unit.");
        text.ShouldContain("Enter a percentage from 0 to 100.");
        ((IHtmlInputElement)form.ByTestId("adjust-rental-percent")).Value.ShouldBe("101");
    }

    [Test]
    public async Task SharesThatAddUpToMoreThanTheWholeLineAreRefused()
    {
        await using Setup setup = await SetupAsync();
        (Guid first, _) = await setup.AddUnitWithIdAsync();
        (Guid second, _) = await setup.AddUnitWithIdAsync();
        (await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/lines/{setup.Expense}/rental-shares",
            new RentalShareRequest(first, 70m, 7),
            Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share",
            [new("fromMonth", "8"), new("rentalUnitId", second.ToString()), new("percent", "40")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await response.DocumentAsync()).ByTestId("adjust-rental-percent").GetAttribute("aria-invalid").ShouldBe("true");
        (await setup.LineAsync(setup.Expense)).RentalShares!.ShouldNotContain(s => s.RentalUnitId == second);
    }

    [Test]
    public async Task AMonthBeforeTheCurrentMonthIsRefusedForARentalShare()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddUnitWithIdAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share",
            [new("fromMonth", "3"), new("rentalUnitId", unit.ToString()), new("percent", "30")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await response.DocumentAsync()).ByTestId("adjust-rental-month").GetAttribute("aria-invalid").ShouldBe("true");
    }

    [Test]
    public async Task AnUnknownRentalUnitIsRefused()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Expense}/adjust/rental-share",
            [new("fromMonth", "8"), new("rentalUnitId", Guid.NewGuid().ToString()), new("percent", "30")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await response.DocumentAsync()).ByTestId("adjust-rental-unit").GetAttribute("aria-invalid").ShouldBe("true");
    }

    [Test]
    public async Task AnIncomeLineCannotCarryARentalShare()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddUnitWithIdAsync();
        Guid income = await setup.AddLineAsync("Tenant utilities", LineDirection.Income);

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{income}/adjust/rental-share",
            [new("fromMonth", "8"), new("rentalUnitId", unit.ToString()), new("percent", "30")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await response.DocumentAsync()).ByTestId("budget-adjust-form-error").TextContent.ShouldNotBeNullOrWhiteSpace();
    }

    [Test]
    public async Task ARentalShareOfAMissingLineClosesThePanelWithAnErrorToast()
    {
        await using Setup setup = await SetupAsync();

        foreach (HttpResponseMessage response in new[]
        {
            await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/rental-share"),
            await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/rental-share", [new("fromMonth", "8")])
        })
        {
            using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        }
    }

    [Test]
    public void TheFormSaysSoWhenThereAreNoRentalUnitsOrNoOpenMonth()
    {
        LineDto line = new(Guid.NewGuid(), Guid.NewGuid(), "Rates", LineDirection.Expense, LineType.Fixed, [], new BeneficiaryDto(Household: true), false);

        BudgetAdjustRentalShareFormModel none = BudgetAdjustRentalShareFormModel.For(2026, Shown(line), line, [], new DateOnly(2026, 7, 1));
        BudgetAdjustRentalShareFormModel frozen = BudgetAdjustRentalShareFormModel.For(2026, Shown(line), line, [new RentalUnitDto(Guid.NewGuid(), "Cottage")], new DateOnly(2027, 1, 1));

        none.Message.ShouldBe("Add a rental unit in the Year tools first.");
        frozen.Message!.ShouldContain("frozen");
    }

    [Test]
    public async Task ANewIncomeLineOffersTheRentalUnitsItCanRecoverUtilitiesFor()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, string name) = await setup.AddUnitWithIdAsync();

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/categories/{setup.Category}/lines/new")).DocumentAsync();

        IHtmlSelectElement select = (IHtmlSelectElement)panel.ByTestId("line-rental-unit");
        select.Name.ShouldBe("rentalUnitId");
        select.Options.Select(o => (o.Value, o.Text)).ShouldContain((unit.ToString(), name));
        select.Options[0].Value.ShouldBe(string.Empty);
    }

    [Test]
    public async Task AMemberAddsAnIncomeLineAsUtilityRecoveryForAUnit()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddUnitWithIdAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines", setup.LineForm("Tenant utilities", "income", unit.ToString()));
        LineDto added = (await setup.LinesAsync()).Single(l => l.Name == "Tenant utilities");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        added.RentalUnitId.ShouldBe(unit);
    }

    [Test]
    public async Task AnExpenseLineCannotBeUtilityRecoveryAndTheFormKeepsTheChoice()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddUnitWithIdAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines", setup.LineForm("Water", "expense", unit.ToString()));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("line-rental-unit").GetAttribute("aria-invalid").ShouldBe("true");
        ((IHtmlSelectElement)form.ByTestId("line-rental-unit")).Value.ShouldBe(unit.ToString());
        (await setup.LinesAsync()).ShouldNotContain(l => l.Name == "Water");
    }

    [Test]
    public async Task AUnitThatIsNotAGuidOrDoesNotExistIsRefused()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage notGuid = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines", setup.LineForm("Tenant", "income", "nope"));
        HttpResponseMessage unknown = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines", setup.LineForm("Tenant", "income", Guid.NewGuid().ToString()));

        notGuid.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await notGuid.DocumentAsync()).ByTestId("line-rental-unit").GetAttribute("aria-invalid").ShouldBe("true");
        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await unknown.DocumentAsync()).ByTestId("line-rental-unit").GetAttribute("aria-invalid").ShouldBe("true");
    }

    [Test]
    public async Task ALineThatIsUtilityRecoverySaysSoWhenItIsChangedAndCannotChangeIt()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, string name) = await setup.AddUnitWithIdAsync();
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines", setup.LineForm("Tenant utilities", "income", unit.ToString()))).EnsureSuccessStatusCode();
        Guid line = (await setup.LinesAsync()).Single(l => l.Name == "Tenant utilities").Id;

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{line}/edit")).DocumentAsync();
        IHtmlDocument other = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Expense}/edit")).DocumentAsync();

        panel.ByTestId("line-recovery-text").TextContent.Trim().ShouldBe($"Utility recovery for {name}");
        panel.FindByTestId("line-rental-unit").ShouldBeNull();
        other.FindByTestId("line-recovery-text").ShouldBeNull();
    }

    private static PlanLineDto Shown(LineDto line) => new(line.Id, line.Name, line.Direction, [], 0m);

    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Rental Member");

        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home", null), Cancellation);
        category.EnsureSuccessStatusCode();
        Guid categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!.Id;
        Setup setup = new(factory, client, year, categoryId, member.Id.Value);
        setup.Expense = await setup.AddLineAsync("Rates", LineDirection.Expense);
        return setup;
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year, Guid category, Guid member) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public Guid Category => category;

        public Guid Expense { get; set; }

        public async Task<Guid> AddLineAsync(string name, LineDirection direction)
        {
            HttpResponseMessage line = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(category, name, direction, LineType.Fixed, [new PayerDto(member, 100)], new BeneficiaryDto(Household: true)),
                Cancellation);
            line.EnsureSuccessStatusCode();
            return (await line.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
        }

        public async Task<string> AddUnitAsync() => (await AddUnitWithIdAsync()).Name;

        public async Task<(Guid Id, string Name)> AddUnitWithIdAsync()
        {
            string name = $"Unit {Guid.NewGuid():N}";
            HttpResponseMessage created = await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest(name), Cancellation);
            created.EnsureSuccessStatusCode();
            return ((await created.Content.ReadFromJsonAsync<RentalUnitDto>(Cancellation))!.Id, name);
        }

        public async Task<IReadOnlyList<RentalUnitDto>> UnitsAsync() =>
            (await client.GetFromJsonAsync<IReadOnlyList<RentalUnitDto>>("/api/rental-units", Cancellation))!;

        public async Task<LineDto> LineAsync(Guid line)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>().GetLineAsync(year, line, Cancellation))!;
        }

        public async Task<IReadOnlyList<LineDto>> LinesAsync()
        {
            PlanDto plan = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;
            List<LineDto> lines = [];
            foreach (PlanLineDto planned in plan.Categories.SelectMany(c => c.Lines))
            {
                lines.Add(await LineAsync(planned.Id));
            }

            return lines;
        }

        // What the line form sends: the member pays all of it, and it is for the household
        public List<KeyValuePair<string, string>> LineForm(string name, string direction, string rentalUnitId) =>
        [
            new("categoryId", category.ToString()),
            new("name", name),
            new("direction", direction),
            new("lineType", "fixed"),
            new("payerId", member.ToString()),
            new("payerPercent", "100"),
            new("beneficiary", "household"),
            new("rentalUnitId", rentalUnitId)
        ];

        public ValueTask DisposeAsync()
        {
            client.Dispose();
            return factory.DisposeAsync();
        }
    }
}

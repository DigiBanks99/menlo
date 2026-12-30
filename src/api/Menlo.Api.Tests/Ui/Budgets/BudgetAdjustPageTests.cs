using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The Adjust panel a line in the category's form opens, and its "From a month onwards" form, against a real
/// PostgreSQL database. The current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetAdjustPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheCategorysFormOffersAdjustOnEachLine()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&edit={setup.Category}&open=all", Cancellation)).DocumentAsync();

        IElement button = page.ByTestId("budget-plan-form").ByTestId("plan-line-adjust");
        button.GetAttribute("aria-label").ShouldBe("Adjust Rates");
        button.GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust");
        button.GetAttribute("hx-target").ShouldBe("#mnl-panel-host");
    }

    [Test]
    public async Task TheAdjustPanelListsFromAMonthOnwards()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust");
        IHtmlDocument panel = await response.DocumentAsync();
        HttpResponseMessage formResponse = await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month");
        IHtmlDocument form = await formResponse.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        panel.ByTestId("budget-adjust-panel-title").TextContent.Trim().ShouldBe("Rates");
        IElement action = panel.ByTestId("adjust-action-from-month");
        action.TextContent.Trim().ShouldBe("From a month onwards");
        action.GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month");
        action.GetAttribute("hx-target").ShouldBe("#budget-adjust-slot");

        IHtmlSelectElement month = (IHtmlSelectElement)form.ByTestId("adjust-from-month");
        month.Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        month.Value.ShouldBe("7");
    }

    [Test]
    public async Task AMemberChangesALineFromAMonthOnwards()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month",
            [new("fromMonth", "9"), new("amount", "2 500.00")]);
        PlanDto plan = (await setup.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{setup.Year}/plan", Cancellation))!;
        PlanLineDto line = plan.Categories.Single().Lines.Single();
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!.ShouldContain("Saved Rates from September");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[7].ShouldBe(0m); // August keeps its plan
        line.Months[8].ShouldBe(2500m);
        line.Months[11].ShouldBe(2500m);
    }

    [Test]
    public async Task TheFormRefusesABadMonthOrAmount()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month",
            [new("fromMonth", "x"), new("amount", "lots")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-from-form").TextContent.ShouldContain("Choose a month from this month to December.");
        form.ByTestId("budget-adjust-from-form").TextContent.ShouldContain("Enter an amount in rand");
    }

    [Test]
    public async Task AMonthBeforeTheCurrentMonthIsRefusedAndSavesNothing()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month",
            [new("fromMonth", "3"), new("amount", "100")]);
        PlanDto plan = (await setup.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{setup.Year}/plan", Cancellation))!;

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await response.DocumentAsync()).FindByTestId("budget-adjust-from-form").ShouldNotBeNull();
        plan.Categories.Single().Lines.Single().Months.ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task AMissingLineClosesThePanelWithAnErrorToast()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
    }

    [Test]
    public async Task TheFormRefusesANegativeAmountAndKeepsWhatWasTyped()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month",
            [new("fromMonth", "10"), new("amount", "-5")]);
        IHtmlDocument form = await response.DocumentAsync();
        PlanDto plan = (await setup.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{setup.Year}/plan", Cancellation))!;

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-from-form").TextContent.ShouldContain("An amount can't be below zero.");
        ((IHtmlSelectElement)form.ByTestId("adjust-from-month")).Value.ShouldBe("10");
        plan.Categories.Single().Lines.Single().Months[9].ShouldBe(0m);
    }

    [Test]
    public async Task TheFormRefusesAMissingMonthAndAMissingAmount()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month", []);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        string text = (await response.DocumentAsync()).ByTestId("budget-adjust-from-form").TextContent;
        text.ShouldContain("Choose a month from this month to December.");
        text.ShouldContain("Enter an amount in rand");
    }

    [Test]
    public async Task AMonthAfterDecemberIsRefused()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month",
            [new("fromMonth", "13"), new("amount", "100")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
    }

    [Test]
    public async Task AMissingLineCannotOpenOrSaveTheForm()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/from-month";

        HttpResponseMessage opened = await setup.Client.HtmxAsync(HttpMethod.Get, url);
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, url, [new("fromMonth", "8"), new("amount", "100")]);

        foreach (HttpResponseMessage response in new[] { opened, saved })
        {
            using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldNotBeNullOrEmpty();
            triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
            triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }
    }

    [Test]
    public async Task AYearWithNoBudgetCannotOpenThePanel()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year + 5000}/lines/{setup.Line}/adjust");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
    }

    [Test]
    public async Task AFrozenYearOffersNoMonthAndNoSave()
    {
        await using Setup setup = await SetupAsync(currentYearOffset: 1);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month")).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/from-month",
            [new("fromMonth", "7"), new("amount", "100")]);

        form.ByTestId("budget-adjust-form-message").TextContent.ShouldContain("frozen");
        form.FindByTestId("adjust-save").ShouldBeNull();
        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
    }

    [Test]
    public async Task TheAdjustPanelOffersOnlyInOneMonthBesideTheOtherActions()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month")).DocumentAsync();

        IElement action = panel.ByTestId("adjust-action-one-month");
        action.TextContent.Trim().ShouldBe("Only in one month");
        action.GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month");
        action.GetAttribute("hx-target").ShouldBe("#budget-adjust-slot");
        panel.QuerySelectorAll("[data-testid^='adjust-action-']").Length.ShouldBe(11);
        IHtmlSelectElement month = (IHtmlSelectElement)form.ByTestId("adjust-one-month");
        month.Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        month.Value.ShouldBe("7");
        form.FindByTestId("adjust-overrides").ShouldBeNull();
        form.ByTestId("budget-adjust-one-month-form").GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month");
    }

    [Test]
    public async Task AMemberChangesOneMonthOnlyAndTheOtherMonthsKeepTheirPlan()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month",
            [new("month", "9"), new("amount", "2 500.00")]);
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!.ShouldContain("Saved Rates for September");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[7].ShouldBe(2200m); // August
        line.Months[8].ShouldBe(2500m); // September
        line.Months[9].ShouldBe(2200m); // October
        line.MonthLayers!.Single(m => m.Month == 9).CalculatedAmount.ShouldBe(2200m);
    }

    [Test]
    public async Task AnOverriddenMonthShowsItsMarkerAndTheCalculatedAmountBeneathInTheGrid()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);
        await setup.OverrideAsync(9, 2500m);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IElement[] cells = [.. page.ByTestId("budget-line-row").QuerySelectorAll("[data-testid='budget-line-amount']")];

        cells.Length.ShouldBe(12);
        IElement overridden = cells[8];
        overridden.GetAttribute("data-overridden").ShouldBe("true");
        overridden.ByTestId("budget-line-override").TextContent.ShouldContain("2\u00a0500.00");
        overridden.ByTestId("budget-line-override").TextContent.ShouldContain("overridden");
        overridden.ByTestId("budget-line-calculated").TextContent.ShouldContain("2\u00a0200.00");
    }

    [Test]
    public async Task AMonthThatIsNotOverriddenShowsNoMarkerAndNoCalculatedAmount()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);
        await setup.OverrideAsync(9, 2500m);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IElement[] cells = [.. page.ByTestId("budget-line-row").QuerySelectorAll("[data-testid='budget-line-amount']")];

        foreach (int index in new[] { 0, 6, 7, 9, 11 })
        {
            cells[index].HasAttribute("data-overridden").ShouldBeFalse();
            cells[index].QuerySelector("[data-testid='budget-line-override']").ShouldBeNull();
            cells[index].QuerySelector("[data-testid='budget-line-calculated']").ShouldBeNull();
        }

        cells[7].PlannedText().ShouldBe("R\u00a02\u00a0200.00");
        page.ByTestId("budget-line-row").QuerySelectorAll("[data-overridden]").Length.ShouldBe(1);
    }

    [Test]
    public async Task AGridWithNoOverridesShowsNoMarkers()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();

        page.QuerySelectorAll("[data-overridden]").Length.ShouldBe(0);
        page.QuerySelectorAll("[data-testid='budget-line-calculated']").Length.ShouldBe(0);
    }

    [Test]
    public async Task AnOverriddenMonthShowsBaselineAndOverrideLettersAndNoOtherMonthShowsAny()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);
        await setup.OverrideAsync(9, 2500m);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IElement[] cells = [.. page.ByTestId("budget-line-row").QuerySelectorAll("[data-testid='budget-line-amount']")];

        cells[8].ByTestId("budget-line-layers").QuerySelectorAll("[data-testid='budget-line-layer']").Select(c => c.GetAttribute("data-mark")).ShouldBe(["B", "O"]);
        cells[8].ByTestId("budget-line-layers").Closest("td").ShouldBe(cells[8]); // chips under the amount, not part of its text
        cells[8].ByTestId("budget-line-layers-description").TextContent.ShouldContain("baseline, override");
        cells[8].ByTestId("budget-line-layers").GetAttribute("aria-hidden").ShouldBe("true");
        foreach (int index in new[] { 0, 5, 6, 7, 9, 11 })
        {
            // Baseline alone, and frozen months with nothing planned, show no letters
            cells[index].QuerySelector("[data-testid='budget-line-layers']").ShouldBeNull();
            cells[index].QuerySelector("[data-testid='budget-line-layers-description']").ShouldBeNull();
        }

        cells[7].PlannedText().ShouldBe("R\u00a02\u00a0200.00");
        page.ByTestId("budget-line-row").QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(1);
    }

    [Test]
    public async Task AGridWithOnlyBaselineAmountsShowsNoLetters()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();

        page.QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(0);
        page.QuerySelectorAll("[data-testid='budget-line-layers-description']").Length.ShouldBe(0);
    }

    [Test]
    public async Task RemovingAnOverrideTakesItsLetterAwayFromTheGrid()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);
        await setup.OverrideAsync(9, 2500m);
        (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/lines/{setup.Line}/overrides/9", Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();

        page.QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(0);
        page.QuerySelectorAll("[data-overridden]").Length.ShouldBe(0);
    }

    [Test]
    public async Task AnEventLinesMonthShowsAnELetterAndItsEmptyMonthsShowNone()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);
        await setup.SetEventAmountAsync(9, 500m);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IElement[] cells = [.. page.ByTestId("budget-line-row").QuerySelectorAll("[data-testid='budget-line-amount']")];

        cells[8].ByTestId("budget-line-layers").TextContent.ShouldBe("E");
        cells[8].ByTestId("budget-line-layers-description").TextContent.ShouldContain("event");
        page.ByTestId("budget-line-row").QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(1);
        cells[9].QuerySelector("[data-testid='budget-line-layers']").ShouldBeNull();
    }

    [Test]
    public async Task TheKeyExplainsEveryLetterInHowToReadTheGrid()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=key&open=all", Cancellation)).DocumentAsync();

        IElement key = page.ByTestId("budget-rail-panel").ByTestId("budget-key");
        key.ByTestId("budget-key-months").TextContent.ShouldContain("frozen");
        key.QuerySelectorAll("[data-testid='budget-key-letter']").Select(e => e.TextContent).ShouldBe(["B", "Y", "C", "S", "P", "L", "W", "E", "O"]);
        key.QuerySelectorAll("[data-testid='budget-key-name']").Select(e => e.TextContent)
            .ShouldBe(["Baseline", "Yearly change", "Conditional change", "Seasonal variation", "Percentage", "Home loan", "Worked out", "Event", "Override"]);
    }

    [Test]
    public async Task OtherRailSectionsDoNotShowTheKey()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument closed = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument triggers = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        closed.FindByTestId("budget-key").ShouldBeNull();
        triggers.FindByTestId("budget-key").ShouldBeNull();
        triggers.FindByTestId("budget-key-layers").ShouldBeNull();
    }

    [Test]
    public async Task TheOneMonthFormListsAnOverrideWithTheCalculatedAmountAndARemoveButton()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);
        await setup.OverrideAsync(9, 2500m);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month")).DocumentAsync();

        IElement item = form.ByTestId("adjust-override");
        item.ByTestId("adjust-override-month").TextContent.ShouldBe($"September {setup.Year}");
        item.ByTestId("adjust-override-amount").TextContent.ShouldBe("R\u00a02\u00a0500.00");
        item.ByTestId("adjust-override-calculated").TextContent.ShouldContain("2\u00a0200.00");
        IElement remove = item.ByTestId("adjust-override-remove");
        remove.GetAttribute("hx-delete").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month/9");
        remove.GetAttribute("aria-label").ShouldBe($"Remove the override on September {setup.Year}");
    }

    [Test]
    public async Task RemovingAnOverrideRestoresTheCalculatedAmountAndTheGridRemovesTheMarker()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);
        await setup.OverrideAsync(9, 2500m);

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month/9");
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month")).DocumentAsync();
        using JsonDocument triggers = JsonDocument.Parse(removed.Triggers());

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!.ShouldContain("Removed the override");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[8].ShouldBe(2200m);
        page.QuerySelectorAll("[data-overridden]").Length.ShouldBe(0);
        form.FindByTestId("adjust-overrides").ShouldBeNull();
    }

    [Test]
    public async Task TheOneMonthFormRefusesABadMonthOrAmountAndSavesNothing()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month",
            [new("month", "x"), new("amount", "lots")]);
        string text = (await response.DocumentAsync()).ByTestId("budget-adjust-one-month-form").TextContent;

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        text.ShouldContain("Choose a month from this month to December.");
        text.ShouldContain("Enter an amount in rand");
        (await setup.OverridesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheOneMonthFormRefusesANegativeAmountAndKeepsWhatWasTyped()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month",
            [new("month", "10"), new("amount", "-5")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-one-month-form").TextContent.ShouldContain("An amount can't be below zero.");
        ((IHtmlSelectElement)form.ByTestId("adjust-one-month")).Value.ShouldBe("10");
        (await setup.OverridesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheOneMonthFormRefusesAMissingMonthAndAMissingAmount()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month", []);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        string text = (await response.DocumentAsync()).ByTestId("budget-adjust-one-month-form").TextContent;
        text.ShouldContain("Choose a month from this month to December.");
        text.ShouldContain("Enter an amount in rand");
    }

    [Test]
    [Arguments("0")]
    [Arguments("13")]
    [Arguments("-1")]
    public async Task AMonthOutsideTheYearIsRefused(string month)
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month",
            [new("month", month), new("amount", "100")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await setup.OverridesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task AMonthBeforeTheCurrentMonthCannotBeOverriddenAndShowsTheReason()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month",
            [new("month", "3"), new("amount", "100")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-one-month-form").TextContent.ShouldContain("current month onwards");
        form.FindByTestId("adjust-save").ShouldNotBeNull();
        (await setup.OverridesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task AnOverrideBeforeTheCurrentMonthCannotBeRemoved()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month/3");

        AssertGone(response);
    }

    [Test]
    public async Task AMonthWithNoOverrideCannotBeRemovedAndSaysSo()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month/9");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();

        AssertGone(response);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("The month has no override to remove.");
        line.Months[8].ShouldBe(2200m);
    }

    [Test]
    public async Task AMonthPastDecemberCannotBeRemoved()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month/13");

        AssertGone(response);
    }

    [Test]
    public async Task AMissingLineCannotOpenSaveOrRemoveAnOverride()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/one-month";

        HttpResponseMessage opened = await setup.Client.HtmxAsync(HttpMethod.Get, url);
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, url, [new("month", "8"), new("amount", "100")]);
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{url}/8");

        AssertGone(opened);
        AssertGone(saved);
        AssertGone(removed);
    }

    [Test]
    public async Task AYearWithNoBudgetCannotOpenSaveOrRemoveAnOverride()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year + 5000}/lines/{setup.Line}/adjust/one-month";

        HttpResponseMessage opened = await setup.Client.HtmxAsync(HttpMethod.Get, url);
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, url, [new("month", "8"), new("amount", "100")]);
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{url}/8");

        AssertGone(opened);
        AssertGone(saved);
        AssertGone(removed);
    }

    [Test]
    public async Task AFrozenYearOffersNoMonthNoSaveAndNoOverridesToRemove()
    {
        await using Setup setup = await SetupAsync(currentYearOffset: 1);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month")).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month",
            [new("month", "7"), new("amount", "100")]);
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month/7");

        form.ByTestId("budget-adjust-form-message").TextContent.ShouldContain("frozen");
        form.FindByTestId("adjust-save").ShouldBeNull();
        form.FindByTestId("adjust-one-month").ShouldBeNull();
        form.FindByTestId("adjust-overrides").ShouldBeNull();
        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        AssertGone(removed);
    }

    [Test]
    public async Task AnOverrideInAFrozenMonthIsNotListedForRemoval()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2200m);
        await setup.OverrideAsync(7, 2500m);
        // The clock moves on to August: July is now frozen, and its override can no longer change
        await using Setup later = await setup.AtAsync(new DateTimeOffset(setup.Year, 8, 15, 10, 0, 0, TimeSpan.Zero));

        IHtmlDocument form = await (await later.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/one-month")).DocumentAsync();

        form.FindByTestId("adjust-overrides").ShouldBeNull();
        ((IHtmlSelectElement)form.ByTestId("adjust-one-month")).Options.Select(o => o.Value).ShouldNotContain("7");
    }

    private string YearlyUrl(Setup setup) => $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/yearly";

    [Test]
    public async Task TheAdjustPanelOffersEveryYearFromAMonthAndItsFormListsTheOpenMonths()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, YearlyUrl(setup))).DocumentAsync();

        IElement action = panel.ByTestId("adjust-action-yearly");
        action.TextContent.Trim().ShouldBe("Every year from a month");
        action.GetAttribute("hx-get").ShouldBe(YearlyUrl(setup));
        action.GetAttribute("hx-target").ShouldBe("#budget-adjust-slot");
        form.ByTestId("budget-adjust-yearly-form").GetAttribute("hx-post").ShouldBe(YearlyUrl(setup));
        ((IHtmlSelectElement)form.ByTestId("adjust-yearly-from")).Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        ((IHtmlSelectElement)form.ByTestId("adjust-yearly-kind")).Options.Select(o => o.Value).ShouldBe(["percent", "amount"]);
        ((IHtmlSelectElement)form.ByTestId("adjust-yearly-kind")).Value.ShouldBe("percent");
        form.FindByTestId("adjust-yearly-changes").ShouldBeNull();
    }

    [Test]
    public async Task AMemberRaisesALineByAPercentageFromAMonthAndTheGridShowsTheYLetter()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", "9"), new("kind", "percent"), new("value", "10")]);
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!.ShouldContain("yearly change on Rates from September");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[7].ShouldBe(2000m); // August is before the change
        line.Months[8].ShouldBe(2200m);
        line.Months[11].ShouldBe(2200m);
        page.QuerySelectorAll("[data-testid='budget-line-layers']").Select(e => e.TextContent).ShouldAllBe(t => t.Contains('Y'));
        page.QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(4); // September to December only
    }

    [Test]
    public async Task AMemberLowersALineByAnAmountWithACommaAndASpaceInIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", "10"), new("kind", "amount"), new("value", "-1 150,50")]);
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        line.Months[8].ShouldBe(2000m);
        line.Months[9].ShouldBe(849.5m);
        line.YearlyChanges!.Single().Amount.ShouldBe(-1150.5m);
        line.YearlyChanges!.Single().Percent.ShouldBeNull();
    }

    [Test]
    public async Task TheYearlyFormListsEachChangeWithItsRateAndMonthAndARemoveButton()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddYearlyAsync(9, percent: 10m);
        await setup.AddYearlyAsync(11, amount: -150m);
        Guid first = (await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges![0].Id;

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, YearlyUrl(setup))).DocumentAsync();

        IElement[] items = [.. form.QuerySelectorAll("[data-testid='adjust-yearly-change']")];
        items.Length.ShouldBe(2);
        items[0].ByTestId("adjust-yearly-change-rate").TextContent.ShouldBe("+10%");
        items[0].ByTestId("adjust-yearly-change-month").TextContent.ShouldBe($"from September {setup.Year}");
        items[1].ByTestId("adjust-yearly-change-rate").TextContent.ShouldBe("−R\u00a0150.00");
        IElement remove = items[0].ByTestId("adjust-yearly-change-remove");
        remove.GetAttribute("hx-delete").ShouldBe($"{YearlyUrl(setup)}/{first}");
        remove.GetAttribute("aria-label").ShouldBe($"Remove the yearly change from September {setup.Year}");
    }

    [Test]
    public async Task RemovingAYearlyChangeRestoresTheBaselineAndTheGridRemovesTheLetter()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddYearlyAsync(9, percent: 10m);
        Guid change = (await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges!.Single().Id;

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{YearlyUrl(setup)}/{change}");
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, YearlyUrl(setup))).DocumentAsync();
        using JsonDocument triggers = JsonDocument.Parse(removed.Triggers());

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!.ShouldContain("Removed the yearly change on Rates");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[8].ShouldBe(2000m);
        page.QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(0);
        form.FindByTestId("adjust-yearly-changes").ShouldBeNull();
    }

    [Test]
    public async Task TheYearlyFormRefusesABadMonthKindAndValueAndSavesNothing()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", "x"), new("kind", "fraction"), new("value", "lots")]);
        string text = (await response.DocumentAsync()).ByTestId("budget-adjust-yearly-form").TextContent;

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        text.ShouldContain("Choose a month from this month to December.");
        text.ShouldContain("Choose whether the change is a percentage or an amount.");
        text.ShouldContain("Enter an amount in rand");
        ((await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task TheYearlyFormRefusesAMissingMonthKindAndValue()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, YearlyUrl(setup), []);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        string text = form.ByTestId("budget-adjust-yearly-form").TextContent;
        text.ShouldContain("Choose a month from this month to December.");
        text.ShouldContain("Choose whether the change is a percentage or an amount.");
        form.ByTestId("adjust-save").ShouldNotBeNull();
        ((await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task APercentageBelowMinusOneHundredIsRefusedAndTheFormKeepsWhatWasTyped()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", "10"), new("kind", "percent"), new("value", "-101")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-yearly-form").TextContent.ShouldContain("A percentage can't be below -100");
        ((IHtmlSelectElement)form.ByTestId("adjust-yearly-from")).Value.ShouldBe("10");
        ((IHtmlSelectElement)form.ByTestId("adjust-yearly-kind")).Value.ShouldBe("percent");
        ((IHtmlInputElement)form.ByTestId("adjust-yearly-value")).Value.ShouldBe("-101");
        form.ByTestId("adjust-yearly-value").GetAttribute("aria-invalid").ShouldBe("true");
        ((await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task AnAmountIsNotHeldToTheMinusOneHundredLimitOfAPercentage()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", "10"), new("kind", "amount"), new("value", "-101")]);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Test]
    public async Task ATextTypedAsAPercentageKeepsTheKindAndShowsAPercentageHint()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", "8"), new("kind", "amount"), new("value", "ten")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((IHtmlSelectElement)form.ByTestId("adjust-yearly-kind")).Value.ShouldBe("amount");
        form.ByTestId("budget-adjust-yearly-form").TextContent.ShouldContain("Enter an amount in rand");
        form.ByTestId("budget-adjust-yearly-form").TextContent.ShouldNotContain("Enter a percentage");
        ((IHtmlInputElement)form.ByTestId("adjust-yearly-value")).Value.ShouldBe("ten");
    }

    [Test]
    [Arguments("0")]
    [Arguments("13")]
    [Arguments("-1")]
    public async Task AMonthOutsideTheYearIsRefusedForAYearlyChange(string month)
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", month), new("kind", "percent"), new("value", "10")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task AYearlyChangeBeforeTheCurrentMonthIsRefusedWithTheReasonAndKeepsWhatWasTyped()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", "3"), new("kind", "percent"), new("value", "10")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-yearly-form").TextContent.ShouldContain("current month or a later one");
        ((IHtmlInputElement)form.ByTestId("adjust-yearly-value")).Value.ShouldBe("10");
        form.FindByTestId("adjust-save").ShouldNotBeNull();
        ((await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task ARefusedYearlyChangeShowsNoYLetterInTheGrid()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        await setup.Client.HtmxAsync(HttpMethod.Post, YearlyUrl(setup), [new("fromMonth", "9"), new("kind", "percent"), new("value", "-500")]);
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();

        page.QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(0);
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months[8].ShouldBe(2000m);
    }

    [Test]
    public async Task ARemovedYearlyChangeIsNotRemovedTwiceOrWhenItDoesNotExist()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddYearlyAsync(9, percent: 10m);
        Guid change = (await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges!.Single().Id;
        (await setup.Client.HtmxAsync(HttpMethod.Delete, $"{YearlyUrl(setup)}/{change}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        HttpResponseMessage again = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{YearlyUrl(setup)}/{change}");
        HttpResponseMessage unknown = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{YearlyUrl(setup)}/{Guid.NewGuid()}");

        AssertGone(again);
        AssertGone(unknown);
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months[8].ShouldBe(2000m);
    }

    [Test]
    public async Task AMissingLineCannotOpenSaveOrRemoveAYearlyChange()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/yearly";

        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Get, url));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Post, url, [new("fromMonth", "8"), new("kind", "percent"), new("value", "10")]));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"{url}/{Guid.NewGuid()}"));
    }

    [Test]
    public async Task AYearWithNoBudgetCannotOpenSaveOrRemoveAYearlyChange()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year + 5000}/lines/{setup.Line}/adjust/yearly";

        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Get, url));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Post, url, [new("fromMonth", "8"), new("kind", "percent"), new("value", "10")]));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"{url}/{Guid.NewGuid()}"));
    }

    [Test]
    public async Task AFrozenYearOffersNoMonthNoSaveAndRefusesAYearlyChange()
    {
        await using Setup setup = await SetupAsync(currentYearOffset: 1);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, YearlyUrl(setup))).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            YearlyUrl(setup),
            [new("fromMonth", "7"), new("kind", "percent"), new("value", "10")]);

        form.ByTestId("budget-adjust-form-message").TextContent.ShouldContain("frozen");
        form.FindByTestId("adjust-save").ShouldBeNull();
        form.FindByTestId("adjust-yearly-from").ShouldBeNull();
        form.FindByTestId("adjust-yearly-value").ShouldBeNull();
        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((await setup.PlanAsync()).Categories.Single().Lines.Single().YearlyChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task AnEventLineDoesNotOfferAYearlyChange()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();

        panel.FindByTestId("adjust-action-yearly").ShouldBeNull();
    }

    private static string SeasonalUrl(Setup setup) => $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/seasonal";

    private static KeyValuePair<string, string>[] SeasonalForm(string kind, string value, params string[] months) =>
        [.. months.Select(m => new KeyValuePair<string, string>("months", m)), new("kind", kind), new("value", value)];

    private static IReadOnlyList<SeasonalVariationDto> Variations(PlanDto plan) =>
        plan.Categories.Single().Lines.Single().SeasonalVariations ?? [];

    // The layer letters of each of the twelve grid cells of the line, January first; empty where it has none
    private static async Task<string[]> LettersAsync(Setup setup)
    {
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        return
        [
            .. page.QuerySelectorAll("[data-testid='budget-line-amount']")
                .Select(cell => cell.QuerySelector("[data-testid='budget-line-layers']")?.TextContent.Trim() ?? string.Empty)
        ];
    }

    [Test]
    public async Task TheAdjustPanelOffersInTheSameMonthsEveryYearAndItsFormOffersEveryMonthUnticked()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, SeasonalUrl(setup))).DocumentAsync();

        IElement action = panel.ByTestId("adjust-action-seasonal");
        action.TextContent.Trim().ShouldBe("In the same months every year");
        action.GetAttribute("hx-get").ShouldBe(SeasonalUrl(setup));
        action.GetAttribute("hx-target").ShouldBe("#budget-adjust-slot");
        form.ByTestId("budget-adjust-seasonal-form").GetAttribute("hx-post").ShouldBe(SeasonalUrl(setup));
        IHtmlInputElement[] months = [.. form.QuerySelectorAll("[data-testid='adjust-seasonal-month']").Cast<IHtmlInputElement>()];
        months.Select(m => m.Value).ShouldBe(["1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12"]);
        months.ShouldAllBe(m => m.Name == "months" && m.Type == "checkbox" && !m.IsChecked);
        form.QuerySelector("label[for='adjust-seasonal-month-1']").ShouldBeNull(); // each label wraps its checkbox
        months[5].ParentElement!.TextContent.Trim().ShouldBe("June");
        form.ByTestId("adjust-seasonal-months").QuerySelector("legend")!.TextContent.ShouldBe("In these months");
        form.ByTestId("adjust-seasonal-months").GetAttribute("aria-describedby").ShouldBe("adjust-seasonal-months-hint");
        form.ByTestId("adjust-seasonal-months-hint").TextContent.ShouldContain("Months before July keep their amounts this year");
        ((IHtmlSelectElement)form.ByTestId("adjust-seasonal-kind")).Options.Select(o => o.Value).ShouldBe(["percent", "amount"]);
        ((IHtmlSelectElement)form.ByTestId("adjust-seasonal-kind")).Value.ShouldBe("percent");
        ((IHtmlInputElement)form.ByTestId("adjust-seasonal-value")).Value.ShouldBeEmpty();
        form.FindByTestId("adjust-seasonal-variations").ShouldBeNull();
        form.FindByTestId("error-adjust-seasonal-months").ShouldBeNull();
        form.FindByTestId("budget-adjust-form-error").ShouldBeNull();
        form.ByTestId("adjust-save").ShouldNotBeNull();
    }

    [Test]
    public async Task AYearNotYetStartedSaysNothingAboutMonthsKeepingTheirAmounts()
    {
        await using Setup setup = await SetupAsync(currentYearOffset: -1);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, SeasonalUrl(setup))).DocumentAsync();

        form.ByTestId("adjust-seasonal-months-hint").TextContent.ShouldBe("Other months keep their baseline.");
        form.QuerySelectorAll("[data-testid='adjust-seasonal-month']").Length.ShouldBe(12);
    }

    [Test]
    public async Task AMemberRaisesALineByAPercentageInChosenMonthsAndOnlyThoseShowTheSLetter()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "25", "12", "8"));
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        string[] letters = await LettersAsync(setup);
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()
            .ShouldBe("Saved a seasonal variation on Rates in August and December.");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[7].ShouldBe(2500m);
        line.Months[11].ShouldBe(2500m);
        line.Months[8].ShouldBe(2000m); // September returns to the baseline
        line.Months[10].ShouldBe(2000m);
        letters.Length.ShouldBe(12);
        letters[7].ShouldContain("S");
        letters[11].ShouldContain("S");
        letters.Where((_, i) => i is not 7 and not 11).ShouldAllBe(l => !l.Contains('S'));
    }

    [Test]
    public async Task AMemberLowersALineInOneMonthByAnAmountWithACommaAndASpaceInIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("amount", "-1 150,50", "10"));
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        line.Months[9].ShouldBe(849.5m);
        line.Months[10].ShouldBe(2000m);
        line.SeasonalVariations!.Single().Amount.ShouldBe(-1150.5m);
        line.SeasonalVariations!.Single().Percent.ShouldBeNull();
    }

    [Test]
    public async Task AVariationThatNamesAFrozenMonthShapesOnlyItsOpenMonthsAndFrozenMonthsShowNoSLetter()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        decimal[] before = (await setup.PlanAsync()).Categories.Single().Lines.Single().Months.ToArray();

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "10", "1", "2", "9"));
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        string[] letters = await LettersAsync(setup);

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        line.SeasonalVariations!.Single().Months.ShouldBe([1, 2, 9]); // kept whole, so year copy carries January and February
        line.Months[0].ShouldBe(before[0]);
        line.Months[1].ShouldBe(before[1]);
        line.Months[8].ShouldBe(2200m);
        letters[0].ShouldNotContain("S");
        letters[1].ShouldNotContain("S");
        letters[8].ShouldContain("S");
    }

    [Test]
    public async Task TheSeasonalFormListsEachVariationWithItsRateAndMonthsAndARemoveButton()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddSeasonalAsync([12, 11], amount: -200m);
        await setup.AddSeasonalAsync([8], percent: 25m);
        await setup.AddSeasonalAsync([6, 7, 9], percent: 7.5m);
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        Guid august = line.SeasonalVariations!.Single(v => v.Months.SequenceEqual([8])).Id;

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, SeasonalUrl(setup))).DocumentAsync();

        form.ByTestId("adjust-seasonal-variations").GetAttribute("aria-label").ShouldBe("Seasonal variations on this line");
        IElement[] items = [.. form.QuerySelectorAll("[data-testid='adjust-seasonal-variation']")];
        items.Length.ShouldBe(3);
        items.Select(i => i.ByTestId("adjust-seasonal-variation-rate").TextContent).ShouldBe(["+7.5%", "+25%", "−R\u00a0200.00"]);
        items.Select(i => i.ByTestId("adjust-seasonal-variation-months").TextContent)
            .ShouldBe(["in June, July and September", "in August", "in November and December"]);
        IElement remove = items[1].ByTestId("adjust-seasonal-variation-remove");
        remove.GetAttribute("hx-delete").ShouldBe($"{SeasonalUrl(setup)}/{august}");
        remove.GetAttribute("aria-label").ShouldBe("Remove the seasonal variation in August");
        remove.GetAttribute("title").ShouldBe("Remove the seasonal variation in August");
        form.QuerySelectorAll("[data-testid='adjust-seasonal-month']").Cast<IHtmlInputElement>().ShouldAllBe(m => !m.IsChecked);
    }

    [Test]
    public async Task RemovingASeasonalVariationRestoresTheBaselineAndTheGridRemovesTheLetter()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddSeasonalAsync([9, 10], percent: 10m);
        Guid variation = Variations(await setup.PlanAsync()).Single().Id;
        (await LettersAsync(setup)).Count(l => l.Contains('S')).ShouldBe(2);

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{SeasonalUrl(setup)}/{variation}");
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        string[] letters = await LettersAsync(setup);
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, SeasonalUrl(setup))).DocumentAsync();
        using JsonDocument triggers = JsonDocument.Parse(removed.Triggers());

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Removed the seasonal variation on Rates.");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[8].ShouldBe(2000m);
        line.Months[9].ShouldBe(2000m);
        letters.ShouldAllBe(l => l.Length == 0);
        form.FindByTestId("adjust-seasonal-variations").ShouldBeNull();
    }

    [Test]
    public async Task TheSLetterIsHiddenFromScreenReadersAndItsMeaningIsReadInstead()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddSeasonalAsync([9], percent: 10m);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IElement september = page.QuerySelectorAll("[data-testid='budget-line-amount']")[8];
        IElement october = page.QuerySelectorAll("[data-testid='budget-line-amount']")[9];

        september.ByTestId("budget-line-layers").GetAttribute("aria-hidden").ShouldBe("true");
        september.ByTestId("budget-line-layers-description").TextContent.ShouldContain("seasonal variation");
        october.FindByTestId("budget-line-layers-description").ShouldBeNull();
    }

    [Test]
    public async Task AnOverrideSitsAboveASeasonalVariationAndBothLettersShow()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddSeasonalAsync([9], percent: 10m);
        await setup.OverrideAsync(9, 500m);

        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        string[] letters = await LettersAsync(setup);

        line.Months[8].ShouldBe(500m);
        line.MonthLayers![8].CalculatedAmount.ShouldBe(2200m);
        letters[8].ShouldBe("BSO"); // one chip per layer
    }

    [Test]
    public async Task TheSeasonalFormRefusesNoMonthsABadKindAndABadValueAndSavesNothing()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("fraction", "lots"));
        IHtmlDocument form = await response.DocumentAsync();
        string text = form.ByTestId("budget-adjust-seasonal-form").TextContent;

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-seasonal-months").TextContent.ShouldBe("Choose at least one month.");
        form.ByTestId("adjust-seasonal-months").GetAttribute("aria-describedby").ShouldBe("adjust-seasonal-months-error");
        form.FindByTestId("adjust-seasonal-months-hint").ShouldBeNull();
        text.ShouldContain("Choose whether the change is a percentage or an amount.");
        text.ShouldContain("Enter an amount in rand");
        form.ByTestId("adjust-seasonal-kind").GetAttribute("aria-invalid").ShouldBe("true");
        form.ByTestId("adjust-seasonal-value").GetAttribute("aria-invalid").ShouldBe("true");
        ((IHtmlInputElement)form.ByTestId("adjust-seasonal-value")).Value.ShouldBe("lots");
        form.ByTestId("adjust-save").ShouldNotBeNull();
        Variations(await setup.PlanAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task AnEmptyPostIsRefusedOnEveryField()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), []);
        IHtmlDocument form = await response.DocumentAsync();
        string text = form.ByTestId("budget-adjust-seasonal-form").TextContent;

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        text.ShouldContain("Choose at least one month.");
        text.ShouldContain("Choose whether the change is a percentage or an amount.");
        text.ShouldContain("Enter an amount in rand");
        Variations(await setup.PlanAsync()).ShouldBeEmpty();
    }

    [Test]
    [Arguments("0")]
    [Arguments("13")]
    [Arguments("-1")]
    [Arguments("June")]
    [Arguments("")]
    [Arguments("6.5")]
    public async Task AMonthThatIsNotAMonthOfTheYearIsRefusedAndTheMonthsStayTicked(string month)
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "10", "8", month));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-seasonal-months").TextContent.ShouldBe("Choose months from January to December.");
        form.QuerySelectorAll("[data-testid='adjust-seasonal-month']").Cast<IHtmlInputElement>()
            .Where(m => m.IsChecked).Select(m => m.Value).ShouldBe(["8"]);
        ((IHtmlInputElement)form.ByTestId("adjust-seasonal-value")).Value.ShouldBe("10");
        Variations(await setup.PlanAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task AMonthNamedTwiceIsRefusedWithTheReason()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "10", "8", "8"));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-form-error").TextContent.ShouldContain("can't name the same month twice");
        Variations(await setup.PlanAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task APercentageBelowMinusOneHundredIsRefusedAndTheFormKeepsWhatWasTickedAndTyped()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "-101", "9", "11"));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-seasonal-value").TextContent.ShouldContain("A percentage can't be below -100");
        form.FindByTestId("error-adjust-seasonal-months").ShouldBeNull();
        form.QuerySelectorAll("[data-testid='adjust-seasonal-month']").Cast<IHtmlInputElement>()
            .Where(m => m.IsChecked).Select(m => m.Value).ShouldBe(["9", "11"]);
        ((IHtmlSelectElement)form.ByTestId("adjust-seasonal-kind")).Value.ShouldBe("percent");
        ((IHtmlInputElement)form.ByTestId("adjust-seasonal-value")).Value.ShouldBe("-101");
        form.ByTestId("adjust-seasonal-value").GetAttribute("aria-invalid").ShouldBe("true");
        Variations(await setup.PlanAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task MinusOneHundredPercentTakesTheChosenMonthsToZero()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "-100", "12"));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months[11].ShouldBe(0m);
    }

    [Test]
    public async Task ASeasonalAmountIsNotHeldToTheMinusOneHundredLimitOfAPercentage()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("amount", "-101", "10"));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Test]
    public async Task ATextTypedAsAnAmountKeepsTheKindAndShowsAnAmountHint()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("amount", "ten", "8"));
        IHtmlDocument form = await response.DocumentAsync();
        string text = form.ByTestId("budget-adjust-seasonal-form").TextContent;

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((IHtmlSelectElement)form.ByTestId("adjust-seasonal-kind")).Value.ShouldBe("amount");
        text.ShouldContain("Enter an amount in rand");
        text.ShouldNotContain("Enter a percentage");
        form.FindByTestId("error-adjust-seasonal-kind").ShouldBeNull();
    }

    [Test]
    public async Task OnlyFrozenMonthsAreRefusedOnTheMonthsWithTheReasonAndKeepWhatWasTicked()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "10", "2", "3"));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-seasonal-months").TextContent.ShouldContain("current month or a later one");
        form.FindByTestId("budget-adjust-form-error").ShouldBeNull();
        form.QuerySelectorAll("[data-testid='adjust-seasonal-month']").Cast<IHtmlInputElement>()
            .Where(m => m.IsChecked).Select(m => m.Value).ShouldBe(["2", "3"]);
        ((IHtmlInputElement)form.ByTestId("adjust-seasonal-value")).Value.ShouldBe("10");
        form.FindByTestId("adjust-save").ShouldNotBeNull();
        Variations(await setup.PlanAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task ARefusedSeasonalVariationShowsNoSLetterInTheGrid()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "-500", "9"));
        await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "10", "3"));
        string[] letters = await LettersAsync(setup);

        letters.ShouldAllBe(l => !l.Contains('S'));
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months[8].ShouldBe(2000m);
    }

    [Test]
    public async Task ARemovedSeasonalVariationIsNotRemovedTwiceOrWhenItDoesNotExist()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddSeasonalAsync([9], percent: 10m);
        Guid variation = Variations(await setup.PlanAsync()).Single().Id;
        (await setup.Client.HtmxAsync(HttpMethod.Delete, $"{SeasonalUrl(setup)}/{variation}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        HttpResponseMessage again = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{SeasonalUrl(setup)}/{variation}");
        HttpResponseMessage unknown = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{SeasonalUrl(setup)}/{Guid.NewGuid()}");
        using JsonDocument triggers = JsonDocument.Parse(unknown.Triggers());

        AssertGone(again);
        AssertGone(unknown);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("The line has no such seasonal variation.");
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months[8].ShouldBe(2000m);
    }

    [Test]
    public async Task AMissingLineCannotOpenSaveOrRemoveASeasonalVariation()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/seasonal";

        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Get, url));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Post, url, SeasonalForm("percent", "10", "8")));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"{url}/{Guid.NewGuid()}"));
    }

    [Test]
    public async Task AYearWithNoBudgetCannotOpenSaveOrRemoveASeasonalVariation()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year + 5000}/lines/{setup.Line}/adjust/seasonal";

        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Get, url));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Post, url, SeasonalForm("percent", "10", "8")));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"{url}/{Guid.NewGuid()}"));
    }

    [Test]
    public async Task AFrozenYearOffersNoMonthsNoSaveAndRefusesASeasonalVariation()
    {
        await using Setup setup = await SetupAsync(currentYearOffset: 1);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, SeasonalUrl(setup))).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "10", "7", "12"));

        form.ByTestId("budget-adjust-form-message").TextContent.ShouldContain("frozen");
        form.FindByTestId("adjust-save").ShouldBeNull();
        form.FindByTestId("adjust-seasonal-months").ShouldBeNull();
        form.FindByTestId("adjust-seasonal-value").ShouldBeNull();
        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        Variations(await setup.PlanAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task AFrozenYearStillListsItsVariationsWithoutTheForm()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        await setup.AddSeasonalAsync([12], percent: 10m);
        await using Setup nextYear = await setup.AtAsync(new DateTimeOffset(setup.Year + 1, 2, 15, 10, 0, 0, TimeSpan.Zero));

        IHtmlDocument form = await (await nextYear.Client.HtmxAsync(HttpMethod.Get, SeasonalUrl(nextYear))).DocumentAsync();

        form.ByTestId("adjust-seasonal-variation-months").TextContent.ShouldBe("in December");
        form.ByTestId("budget-adjust-form-message").TextContent.ShouldContain("frozen");
        form.FindByTestId("adjust-seasonal-months").ShouldBeNull();
    }

    [Test]
    public async Task AnEventLineDoesNotOfferASeasonalVariationAndRefusesOne()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, SeasonalUrl(setup), SeasonalForm("percent", "10", "8"));
        IHtmlDocument form = await saved.DocumentAsync();

        panel.FindByTestId("adjust-action-seasonal").ShouldBeNull();
        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-form-error").TextContent.ShouldContain("no baseline to vary");
        Variations(await setup.PlanAsync()).ShouldBeEmpty();
    }

    private static void AssertGone(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldNotBeNullOrEmpty();
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
    }

    [Test]
    public async Task AnEventLinesAdjustPanelOffersEventAmountsAndWhoPays()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();

        panel.ByTestId("adjust-action-event-amounts").TextContent.Trim().ShouldBe("Event amounts");
        panel.ByTestId("adjust-action-event-amounts").GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts");
        panel.ByTestId("adjust-action-payers").GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers");
        panel.FindByTestId("adjust-action-from-month").ShouldBeNull();
        panel.FindByTestId("adjust-action-one-month").ShouldBeNull();
    }

    [Test]
    public async Task ALineThatIsNotAnEventLineDoesNotOfferEventAmounts()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();
        HttpResponseMessage form = await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts");

        panel.FindByTestId("adjust-action-event-amounts").ShouldBeNull();
        panel.FindByTestId("adjust-action-from-month").ShouldNotBeNull();
        AssertGone(form);
    }

    [Test]
    public async Task TheEventAmountsFormOffersTheOpenMonthsAndSaysEveryMonthPlansNothing()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts")).DocumentAsync();

        ((IHtmlSelectElement)form.ByTestId("adjust-event-month")).Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        form.ByTestId("adjust-event-amounts-empty").TextContent.ShouldContain("R0");
        form.FindByTestId("adjust-event-amounts").ShouldBeNull();
    }

    [Test]
    public async Task AMemberSetsAnEventLinesAmountInOneMonth()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts",
            [new("month", "10"), new("amount", "1 800.00")]);
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!.ShouldContain("Saved Rates for October");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[9].ShouldBe(1800m);
        line.Months.Where((_, i) => i != 9).ShouldAllBe(m => m == 0m); // every other month stays R0
    }

    [Test]
    public async Task TheEventAmountsFormListsTheAmountsTheLineHasAndRemovesOne()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);
        await setup.SetEventAmountAsync(9, 500m);
        await setup.SetEventAmountAsync(11, 750m);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts")).DocumentAsync();
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts/9");
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();

        form.QuerySelectorAll("[data-testid='adjust-event-amount-month']").Select(e => e.TextContent.Trim()).ShouldBe([$"September {setup.Year}", $"November {setup.Year}"]);
        form.ByTestId("adjust-event-amount-remove").GetAttribute("hx-delete")
            .ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts/9");
        form.FindByTestId("adjust-event-amounts-empty").ShouldBeNull();
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        line.Months[8].ShouldBe(0m);
        line.Months[10].ShouldBe(750m);
    }

    [Test]
    public async Task TheEventAmountsFormRefusesABadMonthOrAmountAndKeepsWhatWasTyped()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts",
            [new("month", "x"), new("amount", "lots")]);
        HttpResponseMessage negative = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts",
            [new("month", "10"), new("amount", "-5")]);
        IHtmlDocument form = await response.DocumentAsync();
        IHtmlDocument negativeForm = await negative.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-event-amounts-form").TextContent.ShouldContain("Choose a month from this month to December.");
        form.ByTestId("budget-adjust-event-amounts-form").TextContent.ShouldContain("Enter an amount in rand");
        negative.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        negativeForm.ByTestId("budget-adjust-event-amounts-form").TextContent.ShouldContain("An amount can't be below zero.");
        negativeForm.ByTestId("adjust-amount").GetAttribute("value").ShouldBe("-5");
        ((IHtmlSelectElement)negativeForm.ByTestId("adjust-event-month")).Value.ShouldBe("10");
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months.ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task AFrozenMonthIsRefusedOnTheMonthFieldAndSavesNothing()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts",
            [new("month", "3"), new("amount", "100")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-event-amounts-form").TextContent.ShouldContain("Event amounts can only be set or removed from the current month onwards.");
        ((IHtmlSelectElement)form.ByTestId("adjust-event-month")).Options.Select(o => o.Value).ShouldNotContain("3");
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months.ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task AnEventAmountCannotBeSetOnALineThatIsNotAnEventLine()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts",
            [new("month", "9"), new("amount", "100")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-form-error").TextContent.ShouldContain("Only an event line has amounts in chosen months.");
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months.ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task AMonthWithNoEventAmountCannotBeRemovedAndSaysSo()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);
        await setup.SetEventAmountAsync(9, 500m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts/10");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        AssertGone(response);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("The month has no event amount to remove.");
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months[8].ShouldBe(500m);
    }

    [Test]
    public async Task AFrozenOrPastDecemberMonthCannotBeRemoved()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts/3"));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts/13"));
    }

    [Test]
    public async Task EventAmountsOnAMissingLineOrYearCloseThePanel()
    {
        await using Setup setup = await SetupAsync(lineType: LineType.Event);

        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/event-amounts"));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/event-amounts", [new("month", "9"), new("amount", "1")]));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/event-amounts/9"));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year + 5000}/lines/{setup.Line}/adjust/event-amounts"));
    }

    [Test]
    public async Task EveryMonthFrozenLeavesAMessageAndNoSaveButton()
    {
        await using Setup setup = await SetupAsync(currentYearOffset: 1, lineType: LineType.Event);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/event-amounts")).DocumentAsync();

        form.ByTestId("budget-adjust-form-message").TextContent.ShouldContain("frozen");
        form.FindByTestId("adjust-save").ShouldBeNull();
        form.FindByTestId("adjust-event-month").ShouldBeNull();
        form.FindByTestId("adjust-event-amounts-empty").ShouldBeNull();
    }

    [Test]
    public async Task TheAdjustPanelOffersWhoPaysFromAMonthWithTheCurrentSplit()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers")).DocumentAsync();

        panel.ByTestId("adjust-action-payers").TextContent.Trim().ShouldBe("Who pays from a month");
        panel.ByTestId("adjust-action-payers").GetAttribute("hx-target").ShouldBe("#budget-adjust-slot");
        ((IHtmlSelectElement)form.ByTestId("adjust-payers-month")).Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        form.ByTestId("budget-adjust-payers-form").GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers");
        IElement[] rows = [.. form.ByTestId("budget-adjust-payers-form").QuerySelectorAll("[data-mnl-rows-list] [data-testid='adjust-payer-row']")];
        rows.Length.ShouldBe(1);
        ((IHtmlInputElement)rows[0].ByTestId("adjust-payer-percent")).Value.ShouldBe("100");
        form.ByTestId("adjust-payers-total").TextContent.Trim().ShouldBe("100%");
    }

    [Test]
    public async Task AMemberChangesWhoPaysFromAMonthOnwards()
    {
        await using Setup setup = await SetupAsync();
        Guid first = (await setup.PayersAsync()).Single().UserId;
        Guid second = await setup.ProvisionMemberAsync("Second Payer");

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers",
            [new("fromMonth", "9"), new("payerId", first.ToString()), new("payerPercent", "60"), new("payerId", second.ToString()), new("payerPercent", "40")]);
        LineDto line = (await setup.LineAsync());
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!.ShouldContain("Saved who pays for Rates from September");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Payers.Select(p => p.Percent).ShouldBe([100]); // earlier months keep who paid
        LinePayersDto change = line.PayerChanges!.Single();
        change.FromMonth.ShouldBe(9);
        change.Payers.OrderByDescending(p => p.Percent).Select(p => (p.UserId, p.Percent)).ShouldBe([(first, 60), (second, 40)]);
    }

    [Test]
    public async Task TheFormShowsTheSplitInEffectAfterAChange()
    {
        await using Setup setup = await SetupAsync();
        Guid first = (await setup.PayersAsync()).Single().UserId;
        Guid second = await setup.ProvisionMemberAsync("Second Payer");
        (await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/lines/{setup.Line}/payers",
            new PayersChangeRequest(7, [new PayerDto(first, 70), new PayerDto(second, 30)]),
            Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers")).DocumentAsync();

        form.QuerySelectorAll("[data-mnl-rows-list] [data-testid='adjust-payer-percent']").Select(e => ((IHtmlInputElement)e).Value).Order().ShouldBe(["30", "70"]);
        form.ByTestId("adjust-payers-total").TextContent.Trim().ShouldBe("100%");
    }

    [Test]
    public async Task TheFormRefusesSharesThatDoNotAddTo100AndKeepsWhatWasTyped()
    {
        await using Setup setup = await SetupAsync();
        Guid first = (await setup.PayersAsync()).Single().UserId;

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers",
            [new("fromMonth", "10"), new("payerId", first.ToString()), new("payerPercent", "80")]);
        IHtmlDocument form = await response.DocumentAsync();
        LineDto line = (await setup.LineAsync());

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-adjust-payers-form").TextContent.ShouldContain("The shares add to 80%. They must add to 100%.");
        ((IHtmlSelectElement)form.ByTestId("adjust-payers-month")).Value.ShouldBe("10");
        ((IHtmlInputElement)form.ByTestId("adjust-payer-percent")).Value.ShouldBe("80");
        (line.PayerChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task TheFormRefusesABadMonthAndAnEmptySplit()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers", [new("fromMonth", "x")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        string text = (await response.DocumentAsync()).ByTestId("budget-adjust-payers-form").TextContent;
        text.ShouldContain("Choose a month from this month to December.");
        text.ShouldContain("Add who pays for the line.");
    }

    [Test]
    public async Task AMonthBeforeTheCurrentMonthIsRefusedForWhoPays()
    {
        await using Setup setup = await SetupAsync();
        Guid first = (await setup.PayersAsync()).Single().UserId;

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers",
            [new("fromMonth", "3"), new("payerId", first.ToString()), new("payerPercent", "100")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await response.DocumentAsync()).ByTestId("budget-adjust-payers-form").TextContent.ShouldContain("Who pays can only change from the current month or a later one.");
    }

    [Test]
    public async Task APayerWhoHasNotSignedInIsRefused()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/payers",
            [new("fromMonth", "8"), new("payerId", Guid.NewGuid().ToString()), new("payerPercent", "100")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await response.DocumentAsync()).ByTestId("budget-adjust-payers-form").TextContent.ShouldContain("A payer must be a member who has signed in.");
    }

    [Test]
    public async Task WhoPaysOfAMissingLineClosesThePanelWithAnErrorToast()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/payers");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
    }

    private async Task<Setup> SetupAsync(int currentYearOffset = 0, LineType lineType = LineType.Fixed)
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year + currentYearOffset, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Adjust Member");

        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home", null), Cancellation);
        category.EnsureSuccessStatusCode();
        Guid categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!.Id;
        HttpResponseMessage line = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(categoryId, "Rates", LineDirection.Expense, lineType, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        line.EnsureSuccessStatusCode();
        return new Setup(factory, client, year, categoryId, (await line.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id, fixture);
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year, Guid category, Guid line, PostgresApiFixture fixture)
        : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public Guid Category => category;

        public Guid Line => line;

        public async Task<LineDto> LineAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>().GetLineAsync(year, line, Cancellation))!;
        }

        public async Task<IReadOnlyList<PayerDto>> PayersAsync() => (await LineAsync()).Payers;

        public async Task<Guid> ProvisionMemberAsync(string name) =>
            (await UserApiTestData.ProvisionUserAsync(
                factory.Services,
                externalId: $"external-{Guid.NewGuid():N}",
                email: $"member-{Guid.NewGuid():N}@menlo.app",
                displayName: name)).Id.Value;

        public async Task<PlanDto> PlanAsync() =>
            (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;

        // The months of the line that carry an override
        public async Task<int[]> OverridesAsync() =>
            [.. (await PlanAsync()).Categories.Single().Lines.Single().MonthLayers!.Where(m => m.CalculatedAmount is not null).Select(m => m.Month)];

        public async Task CommitAsync(int fromMonth, decimal amount) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/commits", new CommitRequest(fromMonth, [new LineAmountDto(line, amount)]), Cancellation)).EnsureSuccessStatusCode();

        public async Task SetEventAmountAsync(int month, decimal amount) =>
            (await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{line}/event-amounts/{month}", new EventAmountRequest(amount), Cancellation)).EnsureSuccessStatusCode();

        public async Task AddYearlyAsync(int fromMonth, decimal? percent = null, decimal? amount = null) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{line}/yearly-changes", new YearlyChangeRequest(fromMonth, percent, amount), Cancellation)).EnsureSuccessStatusCode();

        public async Task AddSeasonalAsync(int[] months, decimal? percent = null, decimal? amount = null) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{line}/seasonal-variations", new SeasonalVariationRequest(months, percent, amount), Cancellation)).EnsureSuccessStatusCode();

        public async Task OverrideAsync(int month, decimal amount) =>
            (await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{line}/overrides/{month}", new OverrideRequest(amount), Cancellation)).EnsureSuccessStatusCode();

        // Another app over the same database, with the clock at a different time
        public async Task<Setup> AtAsync(DateTimeOffset now)
        {
            PostgresTestWebApplicationFactory other = fixture.CreateFactory(BudgetOn, now);
            HttpClient otherClient = await other.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
            return new Setup(other, otherClient, year, category, line, fixture);
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

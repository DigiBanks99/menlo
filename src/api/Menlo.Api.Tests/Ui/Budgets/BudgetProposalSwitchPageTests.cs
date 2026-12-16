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
/// Switching proposals on and off from the budget page: the rail's switch, the grid and the months' nets previewing the
/// proposals switched on, and a proposal that clashes with an earlier one blocked with the reason. Against a real
/// PostgreSQL database; the current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetProposalSwitchPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    // ---- Switching on and off ----

    [Test]
    public async Task EveryProposalOffersSwitchOnAndNothingIsPreviewedUntilOneIsSwitchedOn()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        IElement row = Row(page, "Raise rates");
        row.GetAttribute("data-on").ShouldBe("false");
        IElement on = row.ByTestId("budget-proposal-on-button");
        on.GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/proposals/{setup.Raise}/on");
        on.GetAttribute("aria-label").ShouldBe("Switch on Raise rates");
        row.FindByTestId("budget-proposal-off").ShouldBeNull();
        row.FindByTestId("budget-proposal-blocked").ShouldBeNull();
        page.FindByTestId("budget-preview-banner").ShouldBeNull();
        page.FindByTestId("budget-line-was").ShouldBeNull();
        page.FindByTestId("budget-net-was").ShouldBeNull();
    }

    [Test]
    public async Task SwitchingOnShowsTheBannerAndMarksTheRow()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.SwitchOnAsync(setup.Raise);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");
        IElement row = Row(page, "Raise rates");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(response).ShouldBe("Switched on Raise rates. The grid previews it.");
        Raised(response, "budget-changed").ShouldBeTrue();
        IElement banner = page.ByTestId("budget-preview-banner");
        banner.TextContent.ShouldContain("Previewing Raise rates");
        banner.TextContent.ShouldContain("Nothing is saved to the plan.");
        banner.ByTestId("budget-preview-off").GetAttribute("hx-delete").ShouldBe($"/budgets/{setup.Year}/proposals/on");
        banner.ByTestId("budget-preview-off").TextContent.Trim().ShouldBe("Switch off");
        row.GetAttribute("data-on").ShouldBe("true");
        row.ByTestId("budget-proposal-on").TextContent.Trim().ShouldBe("Switched on");
        row.ByTestId("budget-proposal-off").GetAttribute("hx-delete").ShouldBe($"/budgets/{setup.Year}/proposals/{setup.Raise}/on");
        row.FindByTestId("budget-proposal-on-button").ShouldBeNull();
        Row(page, "Lower rates").GetAttribute("data-on").ShouldBe("false");
    }

    [Test]
    public async Task TheGridStrikesThroughThePlansAmountWhereASwitchedOnProposalChangesIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument page = await setup.PageAsync();
        IElement[] cells = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];

        cells[5].FindByTestId("budget-line-was").ShouldBeNull();
        foreach (IElement cell in cells[6..])
        {
            cell.GetAttribute("data-changed").ShouldBe("true");
            Plain(cell.ByTestId("budget-line-was").TextContent).ShouldBe("Was R 1 000.00");
            Plain(cell.ByTestId("budget-line-now").TextContent).ShouldBe("Proposed R 1 200.00");
        }

        LineRow(page, "Water").FindByTestId("budget-line-was").ShouldBeNull();
        (await setup.RatesAsync())[6].ShouldBe(1000m);
    }

    [Test]
    public async Task TheMonthNetsShowThePreviewAndTheStoredNetStruckThrough()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument before = await setup.PageAsync();
        await setup.SwitchOnAsync(setup.Raise);
        IHtmlDocument after = await setup.PageAsync();

        IElement[] beforeNets = [.. before.QuerySelectorAll("[data-testid='budget-month'] [data-testid='budget-net']")];
        IElement[] afterNets = [.. after.QuerySelectorAll("[data-testid='budget-month'] [data-testid='budget-net']")];
        beforeNets.Length.ShouldBe(12);
        beforeNets.ShouldAllBe(net => net.FindByTestId("budget-net-was") == null);
        Plain(beforeNets[6].TextContent).ShouldContain("3 700.00");
        Plain(beforeNets[11].TextContent).ShouldContain("3 700.00");

        afterNets[5].GetAttribute("data-changed").ShouldBe("false");
        Plain(afterNets[5].TextContent).ShouldNotContain("Was");
        foreach (IElement net in afterNets[6..])
        {
            net.GetAttribute("data-changed").ShouldBe("true");
            Plain(net.ByTestId("budget-net-was").TextContent).ShouldBe("Was R 3 700.00");
            Plain(net.ByTestId("budget-net-now").TextContent).ShouldBe("Proposed R 3 500.00");
        }

        IElement year = after.ByTestId("budget-month-year").ByTestId("budget-net");
        Plain(year.ByTestId("budget-net-was").TextContent).ShouldBe("Was R 22 200.00");
        Plain(year.ByTestId("budget-net-now").TextContent).ShouldBe("Proposed R 21 000.00");
    }

    [Test]
    public async Task ANetBelowZeroIsMarkedNegative()
    {
        await using Setup setup = await SetupAsync(income: 800m);

        IHtmlDocument page = await setup.PageAsync();
        IElement net = page.QuerySelectorAll("[data-testid='budget-month']")[6].ByTestId("budget-net");

        Plain(net.TextContent).ShouldContain("−R 500.00");
        net.GetAttribute("data-sign").ShouldBe("negative");
    }

    [Test]
    public async Task AYearWithNoLinesShowsNoNets()
    {
        await using Setup setup = await SetupAsync(withLines: false);

        IHtmlDocument page = await setup.PageAsync();

        page.FindByTestId("budget-net").ShouldBeNull();
    }

    [Test]
    public async Task SwitchingOffRemovesThePreviewAndLeavesThePlanAsItWas()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        HttpResponseMessage off = await setup.SwitchOffAsync(setup.Raise);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        off.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(off).ShouldBe("Switched off Raise rates.");
        Raised(off, "budget-changed").ShouldBeTrue();
        page.FindByTestId("budget-preview-banner").ShouldBeNull();
        page.FindByTestId("budget-line-was").ShouldBeNull();
        page.FindByTestId("budget-net-was").ShouldBeNull();
        Row(page, "Raise rates").GetAttribute("data-on").ShouldBe("false");
        (await setup.RatesAsync()).Skip(6).ShouldAllBe(amount => amount == 1000m);
    }

    [Test]
    public async Task SwitchingOffAProposalThatIsNotOnChangesNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        HttpResponseMessage off = await setup.SwitchOffAsync(setup.WaterBill);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        off.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Row(page, "Raise rates").GetAttribute("data-on").ShouldBe("true");
        page.ByTestId("budget-preview-banner").TextContent.ShouldContain("Previewing Raise rates");
    }

    [Test]
    public async Task SwitchingOffAProposalThatNeverExistedSaysSoWithoutAnError()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage off = await setup.SwitchOffAsync(Guid.NewGuid());

        off.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(off).ShouldBe("Switched off.");
        ToastTone(off).ShouldNotBe("error");
    }

    [Test]
    public async Task SwitchingOnTwiceKeepsOneSwitchAndTheOrder()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.WaterBill);
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument page = await setup.PageAsync();

        page.ByTestId("budget-preview-banner").TextContent.ShouldContain("Previewing Raise rates and Water bill");
        page.ByTestId("budget-preview-off").TextContent.Trim().ShouldBe("Switch all off");
        page.QuerySelectorAll("[data-testid='budget-preview-blocked']").ShouldBeEmpty();
    }

    [Test]
    public async Task SwitchingOffAllRemovesEveryPreview()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.WaterBill);

        HttpResponseMessage off = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/on");
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        off.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(off).ShouldBe("Switched off every proposal.");
        Raised(off, "budget-changed").ShouldBeTrue();
        page.FindByTestId("budget-preview-banner").ShouldBeNull();
        page.QuerySelectorAll("[data-on='true']").ShouldBeEmpty();
    }

    [Test]
    public async Task TheRowFetchedAloneKeepsItsSwitch()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument row = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/proposals/{setup.Raise}")).DocumentAsync();

        row.ByTestId("budget-proposal").GetAttribute("data-on").ShouldBe("true");
        row.FindByTestId("budget-proposal-off").ShouldNotBeNull();
    }

    // ---- Refusals ----

    [Test]
    public async Task SwitchingOnAProposalThatDoesNotExistIsRefused()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.SwitchOnAsync(Guid.NewGuid());
        IHtmlDocument page = await setup.PageAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(response).ShouldBe("error");
        Toast(response).ShouldNotBeNullOrWhiteSpace();
        Raised(response, "budget-changed").ShouldBeTrue();
        page.FindByTestId("budget-preview-banner").ShouldBeNull();
    }

    [Test]
    public async Task SwitchingOnAProposalOfAYearWithNoBudgetIsRefused()
    {
        await using Setup setup = await SetupAsync();
        int noBudget = TestYears.Next();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{noBudget}/proposals/{setup.Raise}/on");

        ToastTone(response).ShouldBe("error");
        (await setup.PageAsync()).FindByTestId("budget-preview-banner").ShouldBeNull();
    }

    [Test]
    public async Task AProposalOfAnotherYearCanNotBeSwitchedOn()
    {
        await using Setup setup = await SetupAsync();
        int other = TestYears.Next();
        (await setup.Client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(other), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{other}/proposals/{setup.Raise}/on");

        ToastTone(response).ShouldBe("error");
        (await (await setup.Client.GetAsync($"/budgets?year={other}&open=all", Cancellation)).DocumentAsync()).FindByTestId("budget-preview-banner").ShouldBeNull();
    }

    [Test]
    public async Task WhenTheFeatureIsOffSwitchingOnIsNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" },
            new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/proposals/{Guid.NewGuid()}/on");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task ADismissedProposalIsNoLongerPreviewedAndDoesNotBreakThePage()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.WaterBill);

        await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/{setup.Raise}");
        HttpResponseMessage response = await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=proposals&open=all", Cancellation);
        IHtmlDocument page = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        page.ByTestId("budget-preview-banner").TextContent.ShouldContain("Previewing Water bill");
        page.ByTestId("budget-preview-banner").TextContent.ShouldNotContain("Raise rates");
        page.QuerySelectorAll("[data-on='true']").Length.ShouldBe(1);
    }

    [Test]
    public async Task AProposalDismissedElsewhereIsForgottenWithoutAnErrorOnTheNextVisit()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/proposals/{setup.Raise}", Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage response = await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation);
        IHtmlDocument page = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        page.FindByTestId("budget-preview-banner").ShouldBeNull();
        page.FindByTestId("budget-line-was").ShouldBeNull();
        page.FindByTestId("budget-net-was").ShouldBeNull();
    }

    // ---- Conflicts ----

    [Test]
    public async Task ASecondProposalChangingTheSameLineInTheSameMonthsIsBlockedWithTheReason()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.Lower);

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");
        IElement blocked = Row(page, "Lower rates").ByTestId("budget-proposal-blocked");

        Plain(blocked.TextContent).ShouldBe("Blocked: it changes Rates in November to December, as Raise rates does. Switch Raise rates off to preview it.");
        blocked.GetAttribute("role").ShouldBe("alert");
        Row(page, "Raise rates").FindByTestId("budget-proposal-blocked").ShouldBeNull();
        IElement[] banner = [.. page.QuerySelectorAll("[data-testid='budget-preview-blocked']")];
        banner.Length.ShouldBe(1);
        banner[0].TextContent.ShouldStartWith("Lower rates: Blocked: it changes Rates in November to December");
        page.ByTestId("budget-preview-banner").TextContent.ShouldContain("Previewing Raise rates");
        page.ByTestId("budget-preview-banner").TextContent.ShouldNotContain("Previewing Raise rates and Lower rates");
    }

    [Test]
    public async Task ABlockedProposalsChangesAreLeftOutOfTheGrid()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.Lower);

        IHtmlDocument page = await setup.PageAsync();
        IElement[] cells = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];

        foreach (IElement cell in cells[10..])
        {
            Plain(cell.ByTestId("budget-line-now").TextContent).ShouldBe("Proposed R 1 200.00");
        }

        Plain(page.ByTestId("budget-month-year").ByTestId("budget-net").ByTestId("budget-net-now").TextContent).ShouldBe("Proposed R 21 000.00");
    }

    [Test]
    public async Task TheProposalSwitchedOnSecondIsTheOneBlocked()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Lower);
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        Row(page, "Raise rates").ByTestId("budget-proposal-blocked").TextContent.ShouldContain("as Lower rates does");
        Row(page, "Lower rates").FindByTestId("budget-proposal-blocked").ShouldBeNull();
        Plain(LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-now']")[0].TextContent).ShouldBe("Proposed R 800.00");
    }

    [Test]
    public async Task SwitchingTheFirstOffUnblocksTheSecond()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.Lower);

        await setup.SwitchOffAsync(setup.Raise);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        Row(page, "Lower rates").FindByTestId("budget-proposal-blocked").ShouldBeNull();
        page.QuerySelectorAll("[data-testid='budget-preview-blocked']").ShouldBeEmpty();
        page.ByTestId("budget-preview-banner").TextContent.ShouldContain("Previewing Lower rates");
        Plain(LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-now']")[0].TextContent).ShouldBe("Proposed R 800.00");
    }

    [Test]
    public async Task ProposalsThatChangeDifferentLinesAreNeitherBlocked()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.WaterBill);

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        page.QuerySelectorAll("[data-testid='budget-proposal-blocked']").ShouldBeEmpty();
        page.QuerySelectorAll("[data-testid='budget-preview-blocked']").ShouldBeEmpty();
        LineRow(page, "Rates").FindByTestId("budget-line-was").ShouldNotBeNull();
        LineRow(page, "Water").FindByTestId("budget-line-was").ShouldNotBeNull();
    }

    [Test]
    public async Task AProposalThatOnlyTouchesMonthsOutsideTheOthersIsNotBlocked()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto early = await setup.AddProposalAsync("Early event", ProposalChangeKind.EventAmount, setup.Service, 8, 900m);
        ProposalDto late = await setup.AddProposalAsync("Late event", ProposalChangeKind.EventAmount, setup.Service, 11, 950m);
        await setup.SwitchOnAsync(early.Id);
        await setup.SwitchOnAsync(late.Id);

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        page.QuerySelectorAll("[data-testid='budget-proposal-blocked']").ShouldBeEmpty();
    }

    // ---- Working and switching together ----

    [Test]
    public async Task AProposalBeingWorkedOnThatClashesWithASwitchedOnOneIsBlockedAndSaysWhy()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{setup.Lower}/work");

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        page.ByTestId("budget-work-banner").TextContent.ShouldContain("Working on Lower rates");
        Row(page, "Lower rates").ByTestId("budget-proposal-blocked").TextContent.ShouldContain("as Raise rates does");
        Row(page, "Lower rates").GetAttribute("data-on").ShouldBe("false");
    }

    [Test]
    public async Task WorkingOnASwitchedOnProposalPreviewsItOnce()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{setup.Raise}/work");

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        page.QuerySelectorAll("[data-testid='budget-proposal-blocked']").ShouldBeEmpty();
        Row(page, "Raise rates").GetAttribute("data-on").ShouldBe("true");
        Plain(LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-now']")[0].TextContent).ShouldBe("Proposed R 1 200.00");
    }

    // ---- Forms never commit a preview ----

    [Test]
    public async Task TheCategoryFormIsFilledFromThePlanNotFromThePreview()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument page = await setup.PageAsync($"&edit={setup.Category}");
        string[] amounts = [.. page.QuerySelectorAll("[data-testid='plan-line-amount']").Select(input => input.GetAttribute("value") ?? string.Empty)];

        amounts.ShouldNotBeEmpty();
        amounts.ShouldNotContain(value => value.Contains("1200"));
        amounts.ShouldContain(value => value.Contains("1000"));
    }

    [Test]
    public async Task SavingTheCategoryFormWhileAProposalIsSwitchedOnLeavesThePlanAmountsAsTheyWere()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        IHtmlDocument page = await setup.PageAsync($"&edit={setup.Category}");
        List<KeyValuePair<string, string>> form = [new("fromMonth", "7")];
        foreach (IElement line in page.QuerySelectorAll("[data-testid='plan-line']"))
        {
            form.Add(new("lineId", line.QuerySelector("input[name='lineId']")!.GetAttribute("value")!));
            form.Add(new("amount", line.ByTestId("plan-line-amount").GetAttribute("value")!));
        }

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/categories/{setup.Category}/commits", form);

        saved.StatusCode.ShouldNotBe(HttpStatusCode.InternalServerError);
        (await setup.RatesAsync()).Skip(6).ShouldAllBe(amount => amount == 1000m);
    }

    // ---- The month table ----

    [Test]
    public async Task TheMonthTableStrikesThroughTheStoredPlanAndNetWhereASwitchedOnProposalChangesThem()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument page = await setup.PageAsync("&month=8");
        IElement rates = MonthLine(page, "Rates");
        IElement net = page.ByTestId("budget-month-net");

        Plain(rates.ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 1 200.00");
        Plain(rates.ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 1 000.00");
        Plain(rates.ByTestId("budget-month-ytd-was").TextContent).ShouldBe("Was R 2 000.00");
        Plain(rates.ByTestId("budget-month-ytd-planned").TextContent).ShouldBe("R 2 400.00");
        Plain(rates.ByTestId("budget-month-variance").TextContent).ShouldBe(string.Empty);
        MonthLine(page, "Water").FindByTestId("budget-month-planned-was").ShouldBeNull();
        Plain(net.ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 3 500.00");
        Plain(net.ByTestId("budget-month-ytd-was").TextContent).ShouldBe("Was R 7 400.00");
        page.QuerySelectorAll("[data-testid='budget-month-category']")
            .ShouldContain(category => category.FindByTestId("budget-month-planned-was") != null);
        (await setup.RatesAsync())[6].ShouldBe(1000m);
    }

    [Test]
    public async Task TheMonthTableOfTheProposalBeingWorkedOnShowsItsChange()
    {
        await using Setup setup = await SetupAsync();
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{setup.Raise}/work")).EnsureSuccessStatusCode();

        IHtmlDocument page = await setup.PageAsync("&month=8");

        Plain(MonthLine(page, "Rates").ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 1 000.00");
        Plain(page.ByTestId("budget-month-net").ByTestId("budget-month-planned-was").TextContent).ShouldBe("Was R 3 700.00");
    }

    [Test]
    public async Task TheMonthTableShowsTheStoredPlanOnlyWhenNothingIsSwitchedOnOrWorkedOn()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync("&month=8");

        page.ByTestId("budget-month-table").ShouldNotBeNull();
        page.FindByTestId("budget-month-planned-was").ShouldBeNull();
        page.FindByTestId("budget-month-ytd-was").ShouldBeNull();
        page.FindByTestId("budget-month-proposed").ShouldBeNull();
        Plain(MonthLine(page, "Rates").ByTestId("budget-month-planned").TextContent).ShouldBe("R 1 000.00");
    }

    [Test]
    public async Task AFrozenMonthInTheMonthTableShowsOnlyStoredFigures()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument page = await setup.PageAsync("&month=6");

        page.FindByTestId("budget-month-planned-was").ShouldBeNull();
        page.FindByTestId("budget-month-ytd-was").ShouldBeNull();
    }

    [Test]
    public async Task OnlyTheFirstOfTwoClashingProposalsChangesTheMonthTable()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.Lower);

        IHtmlDocument page = await setup.PageAsync("&month=11");
        IElement rates = MonthLine(page, "Rates");

        Plain(rates.ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 1 200.00");
        Plain(rates.ByTestId("budget-month-planned").TextContent).ShouldNotContain("800.00");
    }

    [Test]
    public async Task ANewLineAProposalStagesIsInTheMonthTableLabelledAndWithoutAnActual()
    {
        await using Setup setup = await SetupAsync();
        HttpResponseMessage created = await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/proposals",
            new CreateProposalRequest("Add gym"),
            Cancellation);
        ProposalDto proposal = (await created.Content.ReadFromJsonAsync<ProposalDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web), Cancellation))!;
        HttpResponseMessage staged = await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/proposals/{proposal.Id}/changes",
            new StageProposalChangeRequest(
                ProposalChangeKind.NewLine,
                null,
                0,
                0m,
                Line: new AddLineRequest(setup.Category, "Gym", LineDirection.Expense, LineType.Fixed, [new PayerDto(setup.Member, 100)], new BeneficiaryDto(Household: true))),
            new JsonSerializerOptions(JsonSerializerDefaults.Web),
            Cancellation);
        staged.EnsureSuccessStatusCode();
        Guid gymId = (await staged.Content.ReadFromJsonAsync<ProposalChangeDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web), Cancellation))!.LineId!.Value;
        (await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/proposals/{proposal.Id}/changes",
            new StageProposalChangeRequest(ProposalChangeKind.DatedChange, gymId, 8, 450m),
            new JsonSerializerOptions(JsonSerializerDefaults.Web),
            Cancellation)).EnsureSuccessStatusCode();
        await setup.SwitchOnAsync(proposal.Id);

        IHtmlDocument page = await setup.PageAsync("&month=8");
        IElement gym = MonthLine(page, "Gym");

        Plain(gym.ByTestId("budget-month-planned").TextContent).ShouldBe("R 450.00");
        gym.ByTestId("budget-month-proposed").TextContent.Trim().ShouldBe("New in the proposal");
        gym.FindByTestId("budget-month-actual-amount").ShouldBeNull();
        gym.FindByTestId("budget-month-planned-was").ShouldBeNull();
        Plain(page.ByTestId("budget-month-net").ByTestId("budget-month-planned").TextContent).ShouldEndWith("R 3 250.00");
    }

    // ---- The views ----

    [Test]
    public async Task AMemberViewWhileAProposalIsSwitchedOnStrikesThroughTheStoredShareAndNet()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument page = await setup.PageAsync($"&view={setup.Member}");
        IElement[] cells = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];
        IElement[] nets = [.. page.QuerySelectorAll("[data-testid='budget-month'] [data-testid='budget-net']")];

        cells[5].FindByTestId("budget-line-was").ShouldBeNull();
        Plain(cells[6].ByTestId("budget-line-was").TextContent).ShouldBe("Was R 1 000.00");
        Plain(cells[6].ByTestId("budget-line-now").TextContent).ShouldBe("Proposed R 1 200.00");
        LineRow(page, "Water").FindByTestId("budget-line-was").ShouldBeNull();
        nets[5].GetAttribute("data-changed").ShouldBe("false");
        Plain(nets[6].ByTestId("budget-net-was").TextContent).ShouldBe("Was R 3 700.00");
        Plain(nets[6].ByTestId("budget-net-now").TextContent).ShouldBe("Proposed R 3 500.00");
        Plain(page.ByTestId("budget-month-year").ByTestId("budget-net-was").TextContent).ShouldBe("Was R 22 200.00");
        (await setup.RatesAsync())[6].ShouldBe(1000m);
    }

    [Test]
    public async Task TheViewPickerShowsEachChoicesPreviewedNetWithTheStoredNetStruckThrough()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);

        IHtmlDocument page = await setup.PageAsync($"&view={setup.Member}");
        IElement[] choices = [.. page.ByTestId("budget-view-picker").QuerySelectorAll("[data-testid='budget-view-choice']")];

        IElement whole = choices.Single(c => c.ByTestId("budget-view-name").TextContent == "Whole plan");
        IElement household = choices.Single(c => c.ByTestId("budget-view-name").TextContent == "Household");
        IElement member = choices.Single(c => c.GetAttribute("href")!.Contains($"view={setup.Member}", StringComparison.OrdinalIgnoreCase));
        foreach (IElement choice in new[] { whole, household, member })
        {
            Plain(choice.ByTestId("budget-view-net-was").TextContent).ShouldBe("Was R 22 200.00");
            Plain(choice.ByTestId("budget-view-net-now").TextContent).ShouldBe("Proposed R 21 000.00");
        }
    }

    [Test]
    public async Task TheHouseholdViewPreviewsTheSameProposals()
    {
        await using Setup setup = await SetupAsync();
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{setup.Raise}/work")).EnsureSuccessStatusCode();

        IHtmlDocument page = await setup.PageAsync("&view=household");
        IElement[] cells = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];

        Plain(cells[6].ByTestId("budget-line-was").TextContent).ShouldBe("Was R 1 000.00");
        Plain(page.QuerySelectorAll("[data-testid='budget-month'] [data-testid='budget-net']")[6].ByTestId("budget-net-was").TextContent).ShouldBe("Was R 3 700.00");
    }

    [Test]
    public async Task OnlyTheFirstOfTwoClashingProposalsChangesAMemberView()
    {
        await using Setup setup = await SetupAsync();
        await setup.SwitchOnAsync(setup.Raise);
        await setup.SwitchOnAsync(setup.Lower);

        IHtmlDocument page = await setup.PageAsync($"&view={setup.Member}");
        IElement[] cells = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];

        Plain(cells[10].ByTestId("budget-line-now").TextContent).ShouldBe("Proposed R 1 200.00");
        Plain(cells[10].TextContent).ShouldNotContain("800.00");
    }

    [Test]
    public async Task NothingIsStruckThroughInAViewWithNoProposalSwitchedOnOrWorkedOn()
    {
        await using Setup setup = await SetupAsync();

        foreach (string view in new[] { "household", setup.Member.ToString() })
        {
            IHtmlDocument page = await setup.PageAsync($"&view={view}");

            page.FindByTestId("budget-line-was").ShouldBeNull();
            page.FindByTestId("budget-net-was").ShouldBeNull();
            page.FindByTestId("budget-view-net-was").ShouldBeNull();
        }
    }

    [Test]
    public async Task AWhoPaysChangeMovesTheShareBetweenThePayersViewsAndLeavesTheHouseholdAlone()
    {
        await using Setup setup = await SetupAsync();
        User other = await UserApiTestData.ProvisionUserAsync(
            setup.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"other-{Guid.NewGuid():N}@menlo.app",
            displayName: "Other Member");
        ProposalDto move = await setup.AddProposalAsync("Other pays rates");
        (await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/proposals/{move.Id}/changes",
            new StageProposalChangeRequest(ProposalChangeKind.PayersChange, setup.Rates, 8, 0m, Payers: [new PayerDto(other.Id.Value, 100)]),
            new JsonSerializerOptions(JsonSerializerDefaults.Web),
            Cancellation)).EnsureSuccessStatusCode();
        await setup.SwitchOnAsync(move.Id);

        IHtmlDocument payer = await setup.PageAsync($"&view={setup.Member}");
        IHtmlDocument taker = await setup.PageAsync($"&view={other.Id.Value}");
        IHtmlDocument household = await setup.PageAsync("&view=household");

        IElement[] was = [.. LineRow(payer, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];
        Plain(was[7].ByTestId("budget-line-was").TextContent).ShouldBe("Was R 1 000.00");
        Plain(was[7].ByTestId("budget-line-now").TextContent).ShouldBe("Proposed R 0.00");
        was[6].FindByTestId("budget-line-was").ShouldBeNull();
        Plain(payer.QuerySelectorAll("[data-testid='budget-month'] [data-testid='budget-net']")[7].ByTestId("budget-net-now").TextContent).ShouldBe("Proposed R 4 700.00");

        IElement[] now = [.. LineRow(taker, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];
        Plain(now[7].ByTestId("budget-line-was").TextContent).ShouldBe("Was R 0.00");
        Plain(now[7].ByTestId("budget-line-now").TextContent).ShouldBe("Proposed R 1 000.00");
        Plain(taker.QuerySelectorAll("[data-testid='budget-month'] [data-testid='budget-net']")[7].ByTestId("budget-net-now").TextContent).ShouldBe("Proposed \u2212R 1 000.00");

        household.FindByTestId("budget-line-was").ShouldBeNull();
        household.FindByTestId("budget-net-was").ShouldBeNull();
        (await setup.RatesAsync()).ShouldAllBe(amount => amount == 0m || amount == 1000m);
    }

    // ---- Helpers ----

    private static IElement MonthLine(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-month-line']")
            .Single(row => row.ByTestId("budget-month-name").TextContent.Trim() == name);

    private static IElement Row(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-proposal']")
            .Single(row => row.ByTestId("budget-proposal-name").TextContent.Trim() == name);

    private static IElement LineRow(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-line-row']")
            .Single(row => row.ByTestId("budget-line-name").TextContent.Trim() == name);

    // Amounts are grouped with a non-breaking space; compare them with plain ones
    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ').Trim();

    private static string? Toast(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        return triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString();
    }

    private static string? ToastTone(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        return triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString();
    }

    private static bool Raised(HttpResponseMessage response, string name)
    {
        string header = response.Triggers();
        if (string.IsNullOrEmpty(header))
        {
            return false;
        }

        using JsonDocument triggers = JsonDocument.Parse(header);
        return triggers.RootElement.TryGetProperty(name, out _);
    }

    // A budget with a Home category. Rates, a fixed expense of 1 000.00 from July; Water, 300.00 from July; Service, an
    // event line; and Pay, income of 5 000.00 from July. So a month's net from July is 3 700.00. Proposals: Raise rates
    // (Rates to 1 200.00 from July), Lower rates (Rates to 800.00 from November, so it clashes with Raise rates in
    // November and December) and Water bill (Water to 350.00 from September, which clashes with neither).
    private async Task<Setup> SetupAsync(decimal income = 5000m, bool withLines = true)
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Switch Member");

        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home", null), Cancellation);
        category.EnsureSuccessStatusCode();
        Guid categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!.Id;

        async Task<Guid> LineAsync(string name, LineType type, LineDirection direction)
        {
            HttpResponseMessage line = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(categoryId, name, direction, type, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                Cancellation);
            line.EnsureSuccessStatusCode();
            return (await line.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
        }

        Guid rates = Guid.Empty;
        Guid water = Guid.Empty;
        Guid service = Guid.Empty;
        if (withLines)
        {
            rates = await LineAsync("Rates", LineType.Fixed, LineDirection.Expense);
            water = await LineAsync("Water", LineType.Fixed, LineDirection.Expense);
            service = await LineAsync("Service", LineType.Event, LineDirection.Expense);
            Guid pay = await LineAsync("Pay", LineType.Fixed, LineDirection.Income);
            (await client.PostAsJsonAsync(
                $"/api/budgets/{year}/commits",
                new CommitRequest(7, [new LineAmountDto(rates, 1000m), new LineAmountDto(water, 300m), new LineAmountDto(pay, income)]),
                Cancellation)).EnsureSuccessStatusCode();
        }

        Setup setup = new(factory, client, year, categoryId, rates, water, service) { Member = member.Id.Value };
        if (withLines)
        {
            setup.Raise = (await setup.AddProposalAsync("Raise rates", ProposalChangeKind.DatedChange, rates, 7, 1200m)).Id;
            setup.Lower = (await setup.AddProposalAsync("Lower rates", ProposalChangeKind.DatedChange, rates, 11, 800m)).Id;
            setup.WaterBill = (await setup.AddProposalAsync("Water bill", ProposalChangeKind.DatedChange, water, 9, 350m)).Id;
        }
        else
        {
            setup.Raise = (await setup.AddProposalAsync("Raise rates")).Id;
        }

        return setup;
    }

    private sealed class Setup(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year,
        Guid category,
        Guid rates,
        Guid water,
        Guid service) : IAsyncDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public HttpClient Client => client;

        public int Year => year;

        public Guid Category => category;

        public Guid Service => service;

        public Guid Rates => rates;

        public IServiceProvider Services => factory.Services;

        public Guid Member { get; init; }

        public Guid Raise { get; set; }

        public Guid Lower { get; set; }

        // The proposal that changes Water
        public Guid WaterBill { get; set; }

        public async Task<IHtmlDocument> PageAsync(string query = "") =>
            await (await client.GetAsync($"/budgets?year={year}{query}&open=all", Cancellation)).DocumentAsync();

        public Task<HttpResponseMessage> SwitchOnAsync(Guid proposalId) =>
            client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/proposals/{proposalId}/on");

        public Task<HttpResponseMessage> SwitchOffAsync(Guid proposalId) =>
            client.HtmxAsync(HttpMethod.Delete, $"/budgets/{year}/proposals/{proposalId}/on");

        public async Task<ProposalDto> AddProposalAsync(string name, ProposalChangeKind? kind = null, Guid? line = null, int month = 0, decimal amount = 0m)
        {
            HttpResponseMessage created = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest(name), Cancellation);
            created.EnsureSuccessStatusCode();
            ProposalDto proposal = (await created.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation))!;
            if (kind is not null)
            {
                HttpResponseMessage staged = await client.PostAsJsonAsync(
                    $"/api/budgets/{year}/proposals/{proposal.Id}/changes",
                    new StageProposalChangeRequest(kind, line, month, amount),
                    Json,
                    Cancellation);
                staged.EnsureSuccessStatusCode();
            }

            return proposal;
        }

        public async Task<IReadOnlyList<decimal>> RatesAsync() =>
            (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Json, Cancellation))!
                .Categories.SelectMany(c => c.Lines).Single(l => l.Id == rates).Months;

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

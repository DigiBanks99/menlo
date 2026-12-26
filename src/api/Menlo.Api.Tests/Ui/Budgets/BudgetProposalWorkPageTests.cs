using AngleSharp.Dom;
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
/// Working on a proposal from the budget page: "Work on it" in the rail, the banner over the grid, saves staged into
/// the proposal instead of the plan, saves a proposal can't hold refused, and the staged amounts struck through.
/// Against a real PostgreSQL database; the current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetProposalWorkPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    // ---- Work on it, the banner and the session ----

    [Test]
    public async Task EveryProposalOffersWorkOnItAndThereIsNoBannerWhileNoneIsWorkedOn()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddProposalAsync("Zoo trip");

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");
        IElement[] rows = [.. page.QuerySelectorAll("[data-testid='budget-proposal']")];

        page.FindByTestId("budget-work-banner").ShouldBeNull();
        rows.Length.ShouldBe(2);
        rows.ShouldAllBe(row => row.GetAttribute("data-working") == "false");
        rows.ShouldAllBe(row => row.FindByTestId("budget-proposal-stop") == null && row.FindByTestId("budget-proposal-working") == null);
        IElement work = page.ByTestId("budget-proposal-work");
        work.GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/proposals/{setup.Proposal}/work");
        work.GetAttribute("aria-label").ShouldBe("Work on New school");
    }

    [Test]
    public async Task WorkingOnAProposalShowsTheBannerAndMarksItsRow()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto other = await setup.AddProposalAsync("Zoo trip");

        HttpResponseMessage response = await setup.WorkAsync(setup.Proposal);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");
        IElement working = Row(page, "New school");
        IElement notWorking = Row(page, "Zoo trip");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(response).ShouldBe("Working on New school. Saves go into it, not the plan.");
        Raised(response, "budget-changed").ShouldBeTrue();

        IElement banner = page.ByTestId("budget-work-banner");
        banner.TextContent.ShouldContain("Working on New school");
        banner.TextContent.ShouldContain("Saves go into this proposal, not the plan.");
        banner.ByTestId("budget-work-stop").GetAttribute("hx-delete").ShouldBe($"/budgets/{setup.Year}/proposals/work");

        working.GetAttribute("data-working").ShouldBe("true");
        working.ByTestId("budget-proposal-working").TextContent.Trim().ShouldBe("Working on it");
        working.ByTestId("budget-proposal-stop").GetAttribute("aria-label").ShouldBe("Stop working on New school");
        working.FindByTestId("budget-proposal-work").ShouldBeNull();
        notWorking.GetAttribute("data-working").ShouldBe("false");
        notWorking.ByTestId("budget-proposal-work").GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/proposals/{other.Id}/work");
    }

    [Test]
    public async Task TheRowFetchedAloneKeepsItsWorkingState()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        IHtmlDocument row = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/proposals/{setup.Proposal}")).DocumentAsync();

        row.ByTestId("budget-proposal").GetAttribute("data-working").ShouldBe("true");
        row.FindByTestId("budget-proposal-stop").ShouldNotBeNull();
    }

    [Test]
    public async Task WorkingOnAnotherProposalMovesTheBannerToIt()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto other = await setup.AddProposalAsync("Zoo trip");
        await setup.WorkAsync(setup.Proposal);

        await setup.WorkAsync(other.Id);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        page.ByTestId("budget-work-banner").TextContent.ShouldContain("Working on Zoo trip");
        page.QuerySelectorAll("[data-working='true']").Length.ShouldBe(1);
        Row(page, "Zoo trip").GetAttribute("data-working").ShouldBe("true");
    }

    [Test]
    public async Task StoppingRemovesTheBannerAndSavesGoToThePlanAgain()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage stopped = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/work");
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");
        await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);

        stopped.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(stopped).ShouldBe("Stopped working on New school. Saves go to the plan.");
        Raised(stopped, "budget-changed").ShouldBeTrue();
        page.FindByTestId("budget-work-banner").ShouldBeNull();
        Row(page, "New school").GetAttribute("data-working").ShouldBe("false");
        (await setup.RatesAsync())[8].ShouldBe(1500m);
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task StoppingWhileWorkingOnNothingJustSaysSavesGoToThePlan()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage stopped = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/work");

        stopped.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(stopped).ShouldBe("Saves go to the plan.");
    }

    [Test]
    public async Task WorkingOnAProposalThatDoesNotExistIsRefused()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.WorkAsync(Guid.NewGuid());
        IHtmlDocument page = await setup.PageAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(response).ShouldBe("error");
        page.FindByTestId("budget-work-banner").ShouldBeNull();
    }

    [Test]
    public async Task WorkingOnAProposalOfAYearWithNoBudgetIsRefused()
    {
        await using Setup setup = await SetupAsync();
        int noBudget = TestYears.Next();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{noBudget}/proposals/{setup.Proposal}/work");

        ToastTone(response).ShouldBe("error");
        (await setup.PageAsync()).FindByTestId("budget-work-banner").ShouldBeNull();
    }

    [Test]
    public async Task DismissingTheProposalBeingWorkedOnStopsWorkingOnIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/{setup.Proposal}");
        IHtmlDocument page = await setup.PageAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);

        page.FindByTestId("budget-work-banner").ShouldBeNull();
        Toast(saved).ShouldStartWith("Saved Rates");
        (await setup.RatesAsync())[8].ShouldBe(1500m);
    }

    [Test]
    public async Task DismissingAnotherProposalKeepsWorkingOnThisOne()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto other = await setup.AddProposalAsync("Zoo trip");
        await setup.WorkAsync(setup.Proposal);

        await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/{other.Id}");
        IHtmlDocument page = await setup.PageAsync();

        page.ByTestId("budget-work-banner").TextContent.ShouldContain("Working on New school");
    }

    [Test]
    public async Task ASaveAfterTheProposalWasDismissedElsewhereIsRefusedOnceThenGoesToThePlan()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/proposals/{setup.Proposal}", Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage refused = await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);
        decimal afterRefusal = (await setup.RatesAsync())[8];
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);

        refused.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(refused).ShouldBe("error");
        Toast(refused).ShouldNotBeNull().ShouldContain("dismissed or committed, so nothing was saved");
        Raised(refused, "mnl:close-panel").ShouldBeTrue();
        Raised(refused, "budget-changed").ShouldBeTrue();
        afterRefusal.ShouldBe(1000m);
        Toast(saved).ShouldStartWith("Saved Rates");
        (await setup.RatesAsync())[8].ShouldBe(1500m);
    }

    [Test]
    public async Task AProposalDismissedElsewhereTakesTheBannerAway()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/proposals/{setup.Proposal}", Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument page = await setup.PageAsync();

        page.FindByTestId("budget-work-banner").ShouldBeNull();
    }

    [Test]
    public async Task AnotherBrowserSessionOfTheSameMemberIsNotWorkingOnIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        using HttpClient otherBrowser = await setup.Factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);

        IHtmlDocument page = await (await otherBrowser.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        await otherBrowser.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);

        page.FindByTestId("budget-work-banner").ShouldBeNull();
        (await setup.RatesAsync())[8].ShouldBe(1500m);
        (await setup.ChangesAsync()).ShouldBeEmpty();
        (await setup.PageAsync()).FindByTestId("budget-work-banner").ShouldNotBeNull();
    }

    [Test]
    public async Task AnotherMemberInTheSameBrowserSessionIsNotWorkingOnIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpRequestMessage request = new(HttpMethod.Get, $"/budgets?year={setup.Year}");
        request.Headers.Add(TestAuthHandler.OtherUserHeader, $"other-{Guid.NewGuid():N}");
        IHtmlDocument page = await (await setup.Client.SendAsync(request, Cancellation)).DocumentAsync();

        page.FindByTestId("budget-work-banner").ShouldBeNull();
        (await setup.PageAsync()).FindByTestId("budget-work-banner").ShouldNotBeNull();
    }

    [Test]
    public async Task WorkingOnAProposalIsPerYear()
    {
        await using Setup setup = await SetupAsync();
        int otherYear = TestYears.Next();
        (await setup.Client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(otherYear), Cancellation)).EnsureSuccessStatusCode();
        await setup.WorkAsync(setup.Proposal);

        IHtmlDocument other = await (await setup.Client.GetAsync($"/budgets?year={otherYear}&open=all", Cancellation)).DocumentAsync();

        other.FindByTestId("budget-work-banner").ShouldBeNull();
    }

    // ---- Saves staged into the proposal ----

    [Test]
    public async Task FromAMonthOnwardsIsStagedAndThePlanStaysAsItIs()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);
        IReadOnlyList<ProposalChangeDto> changes = await setup.ChangesAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(saved).ShouldBe($"Staged Rates from September {setup.Year} into New school.");
        Raised(saved, "mnl:close-panel").ShouldBeTrue();
        Raised(saved, "budget-changed").ShouldBeTrue();
        (await setup.RatesAsync()).ShouldAllBe(amount => amount == 0m || amount == 1000m);
        ProposalChangeDto change = changes.ShouldHaveSingleItem();
        change.Kind.ShouldBe(ProposalChangeKind.DatedChange);
        change.LineId.ShouldBe(setup.Rates);
        change.Month.ShouldBe(9);
        change.Amount.ShouldBe(1500m);
    }

    [Test]
    public async Task TheGridStrikesThroughThePlansAmountWhereTheProposalChangesIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);

        IHtmlDocument page = await setup.PageAsync();
        IElement row = LineRow(page, "Rates");
        IElement[] cells = [.. row.QuerySelectorAll("[data-testid='budget-line-amount']")];

        cells[7].GetAttribute("data-changed").ShouldBeNull();
        cells[7].FindByTestId("budget-line-was").ShouldBeNull();
        Plain(cells[7].PlannedText()).ShouldBe("R 1 000.00");
        foreach (IElement cell in cells[8..])
        {
            cell.GetAttribute("data-changed").ShouldBe("true");
            cell.ByTestId("budget-line-was").TagName.ShouldBe("DEL");
            Plain(cell.ByTestId("budget-line-was").TextContent).ShouldBe("Was R 1 000.00");
            Plain(cell.ByTestId("budget-line-now").TextContent).ShouldBe("Proposed R 1 500.00");
        }

        IElement total = row.ByTestId("budget-line-total");
        Plain(total.ByTestId("budget-line-was-total").TextContent).ShouldBe("Was R 6 000.00");
        Plain(total.TextContent).ShouldContain("8 000.00");
        row.GetAttribute("data-proposed").ShouldBe("false");
    }

    [Test]
    public async Task TheGridStrikesNothingThroughOnceWorkStops()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);
        await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/work");

        IHtmlDocument page = await setup.PageAsync();

        page.FindByTestId("budget-line-was").ShouldBeNull();
        page.FindByTestId("budget-line-was-total").ShouldBeNull();
        Plain(LineRow(page, "Rates").ByTestId("budget-line-total").TextContent.Trim()).ShouldBe("R 6 000.00");
    }

    [Test]
    public async Task AnInvalidAmountIsShownOnTheFormAndNothingIsStaged()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "-5")]);
        IHtmlDocument form = await saved.DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-amount").TextContent.ShouldContain("can't be below zero");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task AnEventAmountIsStaged()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("event-amounts", setup.Service), [new("month", "10"), new("amount", "2 400.00")]);
        PlanLineDto service = await setup.LineAsync(setup.Service);

        Toast(saved).ShouldBe($"Staged Service for October {setup.Year} into New school.");
        service.Months[9].ShouldBe(0m);
        ProposalChangeDto change = (await setup.ChangesAsync()).ShouldHaveSingleItem();
        change.Kind.ShouldBe(ProposalChangeKind.EventAmount);
        change.Month.ShouldBe(10);
        change.Amount.ShouldBe(2400m);
    }

    [Test]
    public async Task AnEventAmountInAFrozenMonthIsRefusedOnTheMonth()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("event-amounts", setup.Service), [new("month", "3"), new("amount", "2 400.00")]);
        IHtmlDocument form = await saved.DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-event-month").TextContent.ShouldNotBeNullOrWhiteSpace();
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task AConditionalChangeOnAnExistingTriggerIsStaged()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            setup.AdjustUrl("conditional"),
            [new("trigger", setup.Trigger.ToString()), new("kind", "percent"), new("value", "10")]);
        PlanLineDto rates = await setup.LineAsync(setup.Rates);

        Toast(saved).ShouldBe("Staged a change on Rates once New job happens into New school.");
        (rates.ConditionalChanges ?? []).ShouldBeEmpty();
        ProposalChangeDto change = (await setup.ChangesAsync()).ShouldHaveSingleItem();
        change.Kind.ShouldBe(ProposalChangeKind.ConditionalChange);
        change.TriggerId.ShouldBe(setup.Trigger);
        change.Percent.ShouldBe(10m);
    }

    [Test]
    public async Task AConditionalChangeOnAnUnknownTriggerIsRefusedOnTheTrigger()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            setup.AdjustUrl("conditional"),
            [new("trigger", Guid.NewGuid().ToString()), new("kind", "percent"), new("value", "10")]);
        IHtmlDocument form = await saved.DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-conditional-trigger").TextContent.ShouldNotBeNullOrWhiteSpace();
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheCategorysFormStagesOnlyTheLinesWhoseAmountChanged()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/categories/{setup.Category}/commits",
            [new("fromMonth", "8"), new("lineId", setup.Rates.ToString()), new("amount", "1 200.00"),
             new("lineId", setup.Water.ToString()), new("amount", "300.00")]);
        using JsonDocument location = JsonDocument.Parse(saved.Headers.GetValues("HX-Location").Single());

        location.RootElement.GetProperty("path").GetString().ShouldBe($"/budgets?year={setup.Year}&edit={setup.Category}");
        Toast(saved).ShouldBe($"Staged Home from August {setup.Year} into New school.");
        ProposalChangeDto change = (await setup.ChangesAsync()).ShouldHaveSingleItem();
        change.LineId.ShouldBe(setup.Rates);
        change.Month.ShouldBe(8);
        change.Amount.ShouldBe(1200m);
        (await setup.RatesAsync())[7].ShouldBe(1000m);
    }

    [Test]
    public async Task TheCategorysFormWithNothingChangedStagesNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/categories/{setup.Category}/commits",
            [new("fromMonth", "8"), new("lineId", setup.Rates.ToString()), new("amount", "1 000.00"),
             new("lineId", setup.Water.ToString()), new("amount", "300.00")]);
        IHtmlDocument form = await saved.DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-plan-form-error").TextContent.ShouldContain("No amount changed, so nothing was staged into New school.");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheCategorysFormStagesAllOrNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        // The event line has no baseline, so a proposal refuses an amount from a month for it, and Rates isn't staged either
        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/categories/{setup.Category}/commits",
            [new("fromMonth", "8"), new("lineId", setup.Rates.ToString()), new("amount", "1 200.00"),
             new("lineId", setup.Service.ToString()), new("amount", "500.00")]);
        IHtmlDocument form = await saved.DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-plan-form-error").TextContent.ShouldContain("event line");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheCategorysFormOpensWithTheProposedAmounts()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(
            HttpMethod.Get, $"/budgets/{setup.Year}/categories/{setup.Category}/commits/form?fromMonth=9")).DocumentAsync();

        form.QuerySelectorAll("input[name='amount']").Select(i => ((IHtmlInputElement)i).Value).ShouldContain("1500");
    }

    [Test]
    public async Task ANewLineIsStagedAndShowsInTheGridAsNewInTheProposal()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines",
            [new("categoryId", setup.Category.ToString()), new("name", "Gym"), new("direction", "expense"),
             new("lineType", "fixed"), new("payerId", setup.Member.ToString()), new("payerPercent", "100"),
             new("beneficiary", "household")]);
        IHtmlDocument page = await setup.PageAsync();
        PlanDto plan = await setup.PlanAsync();

        Toast(saved).ShouldBe("Staged Gym into New school.");
        plan.Categories.SelectMany(c => c.Lines).ShouldNotContain(l => l.Name == "Gym");
        (await setup.ChangesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.NewLine);
        IElement gym = LineRow(page, "Gym");
        gym.GetAttribute("data-proposed").ShouldBe("true");
        gym.ByTestId("budget-line-proposed").TextContent.ShouldBe("New in the proposal");
        LineRow(page, "Rates").FindByTestId("budget-line-proposed").ShouldBeNull();
    }

    [Test]
    public async Task ANewLineWithoutANameIsRefusedAndNothingIsStaged()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines",
            [new("categoryId", setup.Category.ToString()), new("name", ""), new("direction", "expense"),
             new("lineType", "fixed"), new("payerId", setup.Member.ToString()), new("payerPercent", "100"),
             new("beneficiary", "household")]);

        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task ALineNewInTheProposalCanBeAdjustedIntoIt()
    {
        await using Setup setup = await SetupAsync();
        ProposalChangeDto gym = await setup.StageNewLineAsync("Gym");
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage panel = await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("", gym.LineId!.Value).TrimEnd('/'));
        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("from-month", gym.LineId!.Value), [new("fromMonth", "8"), new("amount", "450.00")]);

        panel.StatusCode.ShouldBe(HttpStatusCode.OK);
        Toast(saved).ShouldBe($"Staged Gym from August {setup.Year} into New school.");
        (await setup.ChangesAsync()).Count.ShouldBe(2);
    }

    [Test]
    public async Task AOneMonthChangeIsStagedAndShowsInThatMonthAlone()
    {
        await using Setup setup = await SetupAsync();
        PlanDto before = await setup.PlanAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("one-month"), [new("month", "9"), new("amount", "1 500.00")]);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("one-month"))).DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(saved).ShouldBe($"Staged Rates for September {setup.Year} only into New school.");
        Raised(saved, "budget-changed").ShouldBeTrue();
        (await setup.ChangesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.Override);
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        IElement[] amounts = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];
        Plain(amounts[8].ByTestId("budget-line-was").TextContent).ShouldContain("1 000.00");
        Plain(amounts[8].ByTestId("budget-line-now").TextContent).ShouldContain("1 500.00");
        amounts.Where((_, i) => i is not 8).Take(11).ShouldAllBe(cell => cell.FindByTestId("budget-line-was") == null);
        Plain(page.ByTestId("budget-proposal-change-text").TextContent).ShouldContain("Rates: R 1 500.00 in September only");
        form.QuerySelectorAll("[data-testid='adjust-override']").Length.ShouldBe(1);
    }

    [Test]
    public async Task ARefusedOneMonthChangeStaysInTheFormAndStagesNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("one-month"), [new("month", "3"), new("amount", "1 500.00")]);
        IHtmlDocument form = await saved.DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.Body!.TextContent.ShouldContain("Overrides can only be set or removed from the current month onwards.");
        ((IHtmlInputElement)form.ByTestId("adjust-amount")).Value.ShouldBe("1 500.00");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task WhoPaysIsStagedAndTheFormThenStartsFromTheProposedSplit()
    {
        await using Setup setup = await SetupAsync();
        Guid other = await setup.AddMemberAsync("Other Payer");
        PlanDto before = await setup.PlanAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("payers"), [new("fromMonth", "7"), new("payerId", other.ToString()), new("payerPercent", "100")]);
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("payers"))).DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(saved).ShouldBe($"Staged who pays for Rates from July {setup.Year} into New school.");
        Raised(saved, "budget-changed").ShouldBeTrue();
        (await setup.ChangesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.PayersChange);
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        ((IHtmlSelectElement)form.QuerySelector("select[name='payerId']")!).Value.ShouldBe(other.ToString());
    }

    [Test]
    public async Task ARefusedSplitStaysInTheFormAndStagesNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage unknown = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("payers"), [new("fromMonth", "9"), new("payerId", Guid.NewGuid().ToString()), new("payerPercent", "100")]);
        HttpResponseMessage short100 = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("payers"), [new("fromMonth", "9"), new("payerId", setup.Member.ToString()), new("payerPercent", "60")]);

        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        short100.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((IHtmlInputElement)(await short100.DocumentAsync()).QuerySelector("input[name='payerPercent']")!).Value.ShouldBe("60");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task ALineNewInTheProposalTakesAOneMonthAmountAndANewSplit()
    {
        await using Setup setup = await SetupAsync();
        Guid other = await setup.AddMemberAsync("Other Payer");
        await setup.WorkAsync(setup.Proposal);
        await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines",
            [new("categoryId", setup.Category.ToString()), new("name", "Gym"), new("direction", "expense"),
             new("lineType", "fixed"), new("payerId", setup.Member.ToString()), new("payerPercent", "100"),
             new("beneficiary", "household")]);
        Guid gym = (await setup.ChangesAsync()).Single().LineId!.Value;

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("payers", gym))).DocumentAsync();
        HttpResponseMessage split = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("payers", gym), [new("fromMonth", "9"), new("payerId", other.ToString()), new("payerPercent", "100")]);
        HttpResponseMessage month = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("one-month", gym), [new("month", "10"), new("amount", "450.00")]);

        ((IHtmlSelectElement)form.QuerySelector("select[name='payerId']")!).Value.ShouldBe(setup.Member.ToString());
        Toast(split).ShouldBe($"Staged who pays for Gym from September {setup.Year} into New school.");
        Toast(month).ShouldBe($"Staged Gym for October {setup.Year} only into New school.");
        (await setup.ChangesAsync()).Select(c => c.Kind)
            .ShouldBe([ProposalChangeKind.NewLine, ProposalChangeKind.PayersChange, ProposalChangeKind.Override]);
    }

    [Test]
    [Arguments("yearly", ProposalChangeKind.YearlyChange)]
    [Arguments("seasonal", ProposalChangeKind.SeasonalVariation)]
    public async Task AChangeThatComesBackEveryYearIsStagedAndShowsInItsMonths(string kind, ProposalChangeKind staged)
    {
        await using Setup setup = await SetupAsync();
        PlanDto before = await setup.PlanAsync();
        await setup.WorkAsync(setup.Proposal);
        bool yearly = kind == "yearly";
        KeyValuePair<string, string>[] form = yearly
            ? [new("fromMonth", "11"), new("kind", "percent"), new("value", "10")]
            : [new("months", "11"), new("months", "12"), new("months", "2"), new("kind", "amount"), new("value", "100.00")];

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl(kind), form);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(saved).ShouldBe(yearly
            ? $"Staged a yearly change on Rates from November {setup.Year} into New school."
            : "Staged a seasonal variation on Rates in February, November and December into New school.");
        Raised(saved, "budget-changed").ShouldBeTrue();
        (await setup.ChangesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(staged);
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        IElement[] amounts = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];
        Plain(amounts[10].ByTestId("budget-line-now").TextContent).ShouldContain("1 100.00");
        Plain(amounts[11].ByTestId("budget-line-now").TextContent).ShouldContain("1 100.00");
        amounts.Take(10).ShouldAllBe(cell => cell.FindByTestId("budget-line-was") == null);
        Plain(page.ByTestId("budget-proposal-change-text").TextContent).ShouldContain(yearly
            ? "Rates: +10% every year from November"
            : "Rates: +R 100.00 in February, November and December every year");
    }

    [Test]
    [Arguments("yearly", "3", "fromMonth", "error-adjust-yearly-month")]
    [Arguments("seasonal", "3", "months", "error-adjust-seasonal-months")]
    public async Task ARefusedChangeEveryYearStaysInTheFormAndStagesNothing(string kind, string month, string field, string error)
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage frozen = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl(kind), [new(field, month), new("kind", "percent"), new("value", "10")]);
        HttpResponseMessage tooLow = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl(kind), [new(field, "9"), new("kind", "percent"), new("value", "-150")]);
        IHtmlDocument form = await frozen.DocumentAsync();

        frozen.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        tooLow.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId(error).TextContent.ShouldNotBeNullOrWhiteSpace();
        ((IHtmlInputElement)form.ByTestId($"adjust-{kind}-value")).Value.ShouldBe("10");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task ChangesThatFollowATriggerAreListedWithWhoPaysTheRentalUnitAndTheTrigger()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, string unitName) = await setup.AddRentalUnitAsync();
        Guid partner = await setup.AddMemberAsync("Ben");
        await setup.StageAsync(new StageProposalChangeRequest(ProposalChangeKind.TriggeredPayers, setup.Rates, TriggerId: setup.Trigger, Payers: [new PayerDto(partner, 100)]));
        await setup.StageAsync(new StageProposalChangeRequest(ProposalChangeKind.TriggeredRentalShare, setup.Rates, Percent: 30m, TriggerId: setup.Trigger, RentalUnitId: unit));

        IHtmlDocument page = await setup.PageAsync("&panel=proposals");
        HttpResponseMessage row = await setup.Client.HtmxAsync(HttpMethod.Get, BudgetProposalsModel.Url(setup.Year, setup.Proposal));

        foreach (string shown in new[] { page.Body!.TextContent, (await row.DocumentAsync()).Body!.TextContent })
        {
            shown.ShouldContain("Rates: Ben 100% once New job happens");
            shown.ShouldContain($"Rates: 30% to {unitName} once New job happens");
        }
    }

    [Test]
    public async Task ARentalShareIsStagedShownInTheUnitsViewAndTheFormStartsFromIt()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, string name) = await setup.AddRentalUnitAsync();
        PlanDto before = await setup.PlanAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("rental-share"), [new("fromMonth", "7"), new("rentalUnitId", unit.ToString()), new("percent", "30")]);
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("rental-share"))).DocumentAsync();
        IHtmlDocument page = await setup.PageAsync($"&panel=proposals&view=rental:{unit}");

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(saved).ShouldBe($"Staged the rental share of Rates from July {setup.Year} into New school.");
        Raised(saved, "budget-changed").ShouldBeTrue();
        (await setup.ChangesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.RentalShareChange);
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        (await setup.LineAsync(setup.Rates)).RentalShares.ShouldBeNull();
        IElement[] amounts = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];
        Plain(amounts[6].ByTestId("budget-line-now").TextContent).ShouldContain("300.00");
        Plain(page.ByTestId("budget-proposal-change-text").TextContent).ShouldContain($"Rates: 30% to {name} from July");
    }

    [Test]
    public async Task ALineNewInTheProposalTakesARentalShareAndShowsAsNewInTheUnitsView()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddRentalUnitAsync();
        await setup.WorkAsync(setup.Proposal);
        await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/lines",
            [new("categoryId", setup.Category.ToString()), new("name", "Gym"), new("direction", "expense"),
             new("lineType", "fixed"), new("payerId", setup.Member.ToString()), new("payerPercent", "100"),
             new("beneficiary", "household")]);
        Guid gym = (await setup.ChangesAsync()).Single().LineId!.Value;

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("rental-share", gym))).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("rental-share", gym), [new("fromMonth", "9"), new("rentalUnitId", unit.ToString()), new("percent", "50")]);
        IHtmlDocument page = await setup.PageAsync($"&view=rental:{unit}");

        ((IHtmlInputElement)form.ByTestId("adjust-rental-percent")).Value.ShouldBe("0");
        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        LineRow(page, "Gym").TextContent.ShouldContain("New in the proposal");
    }

    [Test]
    public async Task ARefusedRentalShareStaysInTheFormAndStagesNothing()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddRentalUnitAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage unknown = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("rental-share"), [new("fromMonth", "9"), new("rentalUnitId", Guid.NewGuid().ToString()), new("percent", "30")]);
        HttpResponseMessage tooMuch = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("rental-share"), [new("fromMonth", "9"), new("rentalUnitId", unit.ToString()), new("percent", "130")]);

        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await unknown.DocumentAsync()).ByTestId("adjust-rental-unit").GetAttribute("aria-invalid").ShouldBe("true");
        tooMuch.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((IHtmlInputElement)(await tooMuch.DocumentAsync()).ByTestId("adjust-rental-percent")).Value.ShouldBe("130");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task APercentageIsStagedAndTheFormAndThePanelStartFromIt()
    {
        await using Setup setup = await SetupAsync();
        PlanDto before = await setup.PlanAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("percentage"), [new("rate", "10"), new("base", $"line:{setup.Water}")]);
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("percentage"))).DocumentAsync();
        IHtmlDocument watersForm = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("percentage", setup.Water))).DocumentAsync();
        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Rates}/adjust")).DocumentAsync();
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(saved).ShouldBe("Staged Rates as 10% of Water into New school.");
        Raised(saved, "budget-changed").ShouldBeTrue();
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        form.ByTestId("adjust-percentage-current-text").TextContent.ShouldBe("10% of Water");
        ((IHtmlSelectElement)watersForm.ByTestId("adjust-percentage-base")).Options.Select(o => o.TextContent).ShouldNotContain("Home > Rates");
        panel.ByTestId("adjust-action-percentage").TextContent.Trim().ShouldBe("Its percentage");
        panel.FindByTestId("adjust-action-from-month").ShouldBeNull();
        IElement[] amounts = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];
        Plain(amounts[6].ByTestId("budget-line-now").TextContent).ShouldContain("30.00");
        page.ByTestId("budget-proposal-change-text").TextContent.Trim().ShouldBe("Rates: 10% of Water");
    }

    [Test]
    public async Task APercentageOfALineNewInTheProposalIsOfferedPreviewedAndStaged()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        Guid gym = (await setup.StageNewLineAsync("Gym")).LineId!.Value;
        await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("from-month", gym), [new("fromMonth", "7"), new("amount", "400.00")]);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(
            HttpMethod.Get, $"{setup.AdjustUrl("percentage")}?refresh=1&rate=50&base=line:{gym}")).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("percentage"), [new("rate", "50"), new("base", $"line:{gym}")]);
        IHtmlDocument page = await setup.PageAsync();

        Plain(form.ByTestId("adjust-percentage-preview").TextContent).ShouldContain("it plans R 200.00 (50% of Gym)");
        Toast(saved).ShouldBe("Staged Rates as 50% of Gym into New school.");
        Plain(LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")[6].ByTestId("budget-line-now").TextContent).ShouldContain("200.00");
    }

    [Test]
    public async Task ClearingAPercentageThePlanHoldsIsStagedAndOneOnlyTheProposalHoldsIsTakenOut()
    {
        await using Setup setup = await SetupAsync();
        (await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("percentage"), [new("rate", "10"), new("base", $"line:{setup.Water}")]))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage staged = await setup.Client.HtmxAsync(HttpMethod.Delete, setup.AdjustUrl("percentage"));
        ProposalChangeDto change = (await setup.ChangesAsync()).ShouldHaveSingleItem();
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");
        Guid gym = (await setup.StageNewLineAsync("Gym")).LineId!.Value;
        await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("percentage", gym), [new("rate", "10"), new("base", $"line:{setup.Water}")]);
        HttpResponseMessage takenOut = await setup.Client.HtmxAsync(HttpMethod.Delete, setup.AdjustUrl("percentage", gym));

        Toast(staged).ShouldBe("Staged Rates as no longer a percentage into New school. Its amounts are typed again, from what it plans now.");
        change.Kind.ShouldBe(ProposalChangeKind.PercentageChange);
        change.Percentage.ShouldBeNull();
        page.ByTestId("budget-proposal-change-text").TextContent.Trim().ShouldBe("Rates: no longer a percentage");
        (await setup.LineAsync(setup.Rates)).Percentage.ShouldNotBeNull();
        Toast(takenOut).ShouldBe("Took the percentage on Gym out of New school.");
        (await setup.ChangesAsync()).Select(c => c.Kind).ShouldBe([ProposalChangeKind.PercentageChange, ProposalChangeKind.NewLine]);
    }

    [Test]
    public async Task ARefusedPercentageStaysInTheFormAndStagesNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage tooMuch = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("percentage"), [new("rate", "130"), new("base", $"line:{setup.Water}")]);
        HttpResponseMessage unknown = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("percentage"), [new("rate", "10"), new("base", $"line:{Guid.NewGuid()}")]);
        HttpResponseMessage itself = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("percentage"), [new("rate", "10"), new("base", $"line:{setup.Rates}")]);
        HttpResponseMessage gone = await setup.Client.HtmxAsync(
            HttpMethod.Post, setup.AdjustUrl("percentage", Guid.NewGuid()), [new("rate", "10"), new("base", $"line:{setup.Water}")]);

        tooMuch.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((IHtmlInputElement)(await tooMuch.DocumentAsync()).ByTestId("adjust-percentage-rate")).Value.ShouldBe("130");
        (await tooMuch.DocumentAsync()).FindByTestId("error-adjust-percentage-rate").ShouldNotBeNull();
        unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await unknown.DocumentAsync()).FindByTestId("error-adjust-percentage-base").ShouldNotBeNull();
        itself.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await itself.DocumentAsync()).FindByTestId("budget-adjust-form-error").ShouldNotBeNull();
        gone.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(gone).ShouldBe("error");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    // ---- Saves a proposal can't hold are refused ----

    [Test]
    public async Task ChangingALineWhileWorkingIsRefused()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Put,
            $"/budgets/{setup.Year}/lines/{setup.Rates}",
            [new("categoryId", setup.Category.ToString()), new("name", "Municipal rates"), new("direction", "expense"),
             new("lineType", "fixed"), new("payerId", setup.Member.ToString()), new("payerPercent", "100"),
             new("beneficiary", "household")]);
        IHtmlDocument form = await saved.DocumentAsync();

        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-line-form-error").TextContent.ShouldContain("Changing a line can't go into a proposal.");
        (await setup.LineAsync(setup.Rates)).Name.ShouldBe("Rates");
    }

    [Test]
    public async Task RemovingALineWhileWorkingIsRefused()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/lines/{setup.Rates}");
        IHtmlDocument form = await removed.DocumentAsync();

        removed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("budget-line-remove-error").TextContent.ShouldContain("Removing a line can't go into a proposal.");
        (await setup.PlanAsync()).Categories.SelectMany(c => c.Lines).ShouldContain(l => l.Id == setup.Rates);
    }

    [Test]
    public async Task WithoutWorkingOnAProposalSavesStillGoToThePlan()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("one-month"), [new("month", "9"), new("amount", "1 800.00")]);

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await setup.RatesAsync())[8].ShouldBe(1800m);
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    // ---- Removing a change stages the removal, or takes out one only the proposal has ----

    [Test]
    [Arguments("override", "the override on Rates for September")]
    [Arguments("yearly", "the yearly change on Rates")]
    [Arguments("seasonal", "the seasonal variation on Rates")]
    [Arguments("conditional", "the change on Rates that follows a trigger")]
    [Arguments("event", "the event amount on Service for October")]
    public async Task RemovingAChangeWhileWorkingStagesTheRemovalAndThePlanKeepsIt(string kind, string what)
    {
        await using Setup setup = await SetupAsync();
        string url = await setup.AddPlanChangeAsync(kind);
        PlanDto before = await setup.PlanAsync();
        await setup.WorkAsync(setup.Proposal);
        IHtmlDocument listed = await setup.FormAsync(url);

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, url);

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(removed).ShouldNotBe("error");
        Toast(removed).ShouldNotBeNull().ShouldStartWith($"Staged removing {what}");
        Raised(removed, "budget-changed").ShouldBeTrue();
        Raised(removed, "mnl:close-panel").ShouldBeTrue();
        (await setup.ChangesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.Removal);
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        listed.QuerySelectorAll($"[hx-delete='{url}']").Length.ShouldBe(1);
        listed.FindByTestId("adjust-in-proposal").ShouldBeNull();
        (await setup.FormAsync(url)).QuerySelectorAll($"[hx-delete='{url}']").ShouldBeEmpty();
    }

    [Test]
    [Arguments("override")]
    [Arguments("yearly")]
    [Arguments("seasonal")]
    [Arguments("conditional")]
    [Arguments("event")]
    public async Task RemovingAChangeOnlyTheProposalHasTakesItOut(string kind)
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        (string form, KeyValuePair<string, string>[] fields) = kind switch
        {
            "override" => (setup.AdjustUrl("one-month"), new KeyValuePair<string, string>[] { new("month", "9"), new("amount", "1 500.00") }),
            "yearly" => (setup.AdjustUrl("yearly"), [new("fromMonth", "9"), new("kind", "percent"), new("value", "10")]),
            "seasonal" => (setup.AdjustUrl("seasonal"), [new("months", "12"), new("kind", "percent"), new("value", "10")]),
            "conditional" => (setup.AdjustUrl("conditional"), [new("trigger", setup.Trigger.ToString()), new("kind", "percent"), new("value", "10")]),
            _ => (setup.AdjustUrl("event-amounts", setup.Service), [new("month", "10"), new("amount", "2 400.00")])
        };
        (await setup.Client.HtmxAsync(HttpMethod.Post, form, fields)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Guid staged = (await setup.ChangesAsync()).ShouldHaveSingleItem().Id;
        string url = kind switch { "override" => $"{form}/9", "event" => $"{form}/10", _ => $"{form}/{staged}" };
        IHtmlDocument listed = await setup.FormAsync(url);

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, url);

        listed.ByTestId("adjust-in-proposal").TextContent.ShouldBe("In the proposal");
        listed.QuerySelectorAll($"[hx-delete='{url}']").ShouldHaveSingleItem().GetAttribute("aria-label")
            .ShouldNotBeNull().ShouldEndWith("out of the proposal");
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(removed).ShouldNotBeNull().ShouldEndWith("out of New school.");
        (await setup.ChangesAsync()).ShouldBeEmpty();
        (await setup.FormAsync(url)).FindByTestId("adjust-in-proposal").ShouldBeNull();
    }

    [Test]
    public async Task RemovingAChangeThatHasGoneWhileWorkingSaysSo()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, setup.AdjustUrl($"yearly/{Guid.NewGuid()}"));

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(removed).ShouldBe("error");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    [Arguments("from-month")]
    [Arguments("one-month")]
    [Arguments("payers")]
    [Arguments("yearly")]
    [Arguments("seasonal")]
    [Arguments("conditional")]
    [Arguments("triggered-payers")]
    [Arguments("triggered-rental-share")]
    [Arguments("event-amounts")]
    [Arguments("percentage")]
    [Arguments("clear-percentage")]
    [Arguments("remove-override")]
    [Arguments("remove-yearly")]
    [Arguments("remove-seasonal")]
    [Arguments("remove-conditional")]
    [Arguments("remove-triggered-payers")]
    [Arguments("remove-triggered-rental-share")]
    [Arguments("remove-event-amount")]
    [Arguments("add-line")]
    [Arguments("change-line")]
    [Arguments("remove-line")]
    [Arguments("add-trigger")]
    [Arguments("change-trigger")]
    [Arguments("mark-trigger")]
    public async Task EverySaveAfterTheProposalWasDismissedElsewhereIsRefusedOnce(string save)
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        PlanDto before = await setup.PlanAsync();
        (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/proposals/{setup.Proposal}", Cancellation)).EnsureSuccessStatusCode();
        string lines = $"/budgets/{setup.Year}/lines";
        KeyValuePair<string, string>[] line =
        [
            new("categoryId", setup.Category.ToString()), new("name", "Gym"), new("direction", "expense"),
            new("lineType", "fixed"), new("payerId", setup.Member.ToString()), new("payerPercent", "100"),
            new("beneficiary", "household")
        ];
        (HttpMethod method, string url, KeyValuePair<string, string>[]? form) = save switch
        {
            "from-month" => (HttpMethod.Post, setup.AdjustUrl("from-month"), [new("fromMonth", "9"), new("amount", "1 500.00")]),
            "one-month" => (HttpMethod.Post, setup.AdjustUrl("one-month"), [new("month", "9"), new("amount", "1 500.00")]),
            "payers" => (HttpMethod.Post, setup.AdjustUrl("payers"), [new("fromMonth", "9"), new("payerId", setup.Member.ToString()), new("payerPercent", "100")]),
            "yearly" => (HttpMethod.Post, setup.AdjustUrl("yearly"), [new("fromMonth", "9"), new("kind", "percent"), new("value", "10")]),
            "seasonal" => (HttpMethod.Post, setup.AdjustUrl("seasonal"), [new("months", "12"), new("kind", "percent"), new("value", "10")]),
            "conditional" => (HttpMethod.Post, setup.AdjustUrl("conditional"), [new("trigger", setup.Trigger.ToString()), new("kind", "percent"), new("value", "10")]),
            "triggered-payers" => (HttpMethod.Post, setup.AdjustUrl("triggered-payers"), [new("trigger", setup.Trigger.ToString()), new("payerId", setup.Member.ToString()), new("payerPercent", "100")]),
            "triggered-rental-share" => (HttpMethod.Post, setup.AdjustUrl("triggered-rental-share"), [new("trigger", setup.Trigger.ToString()), new("rentalUnitId", Guid.NewGuid().ToString()), new("percent", "30")]),
            "event-amounts" => (HttpMethod.Post, setup.AdjustUrl("event-amounts", setup.Service), [new("month", "10"), new("amount", "2 400.00")]),
            "percentage" => (HttpMethod.Post, setup.AdjustUrl("percentage"), [new("rate", "10"), new("base", $"line:{setup.Water}")]),
            "clear-percentage" => (HttpMethod.Delete, setup.AdjustUrl("percentage"), null),
            "remove-override" => (HttpMethod.Delete, setup.AdjustUrl("one-month/9"), null),
            "remove-yearly" => (HttpMethod.Delete, setup.AdjustUrl($"yearly/{Guid.NewGuid()}"), null),
            "remove-seasonal" => (HttpMethod.Delete, setup.AdjustUrl($"seasonal/{Guid.NewGuid()}"), null),
            "remove-conditional" => (HttpMethod.Delete, setup.AdjustUrl($"conditional/{Guid.NewGuid()}"), null),
            "remove-triggered-payers" => (HttpMethod.Delete, setup.AdjustUrl($"triggered-payers/{Guid.NewGuid()}"), null),
            "remove-triggered-rental-share" => (HttpMethod.Delete, setup.AdjustUrl($"triggered-rental-share/{Guid.NewGuid()}"), null),
            "remove-event-amount" => (HttpMethod.Delete, setup.AdjustUrl("event-amounts/10", setup.Service), null),
            "add-line" => (HttpMethod.Post, lines, line),
            "change-line" => (HttpMethod.Put, $"{lines}/{setup.Rates}", line),
            "add-trigger" => (HttpMethod.Post, setup.TriggersUrl, [new("name", "Bonus"), new("month", "9")]),
            "change-trigger" => (HttpMethod.Put, $"{setup.TriggersUrl}/{setup.Trigger}", [new("name", "Bonus"), new("month", "10")]),
            "mark-trigger" => (HttpMethod.Post, $"{setup.TriggersUrl}/{setup.Trigger}/realize", null),
            _ => (HttpMethod.Delete, $"{lines}/{setup.Rates}", (KeyValuePair<string, string>[]?)null)
        };

        HttpResponseMessage refused = await setup.Client.HtmxAsync(method, url, form);

        refused.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(refused).ShouldBe("error");
        Toast(refused).ShouldNotBeNull().ShouldContain("dismissed or committed, so nothing was saved");
        Raised(refused, "mnl:close-panel").ShouldBeTrue();
        Raised(refused, "budget-changed").ShouldBeTrue();
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        (await setup.PageAsync()).FindByTestId("budget-work-banner").ShouldBeNull();
    }

    [Test]
    public async Task TheCategorysFormAfterTheProposalWasDismissedElsewhereIsRefusedOnce()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/proposals/{setup.Proposal}", Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage refused = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/categories/{setup.Category}/commits",
            [new("fromMonth", "8"), new("lineId", setup.Rates.ToString()), new("amount", "1 200.00")]);
        decimal afterRefusal = (await setup.RatesAsync())[7];
        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/categories/{setup.Category}/commits",
            [new("fromMonth", "8"), new("lineId", setup.Rates.ToString()), new("amount", "1 200.00")]);

        ToastTone(refused).ShouldBe("error");
        Toast(refused).ShouldNotBeNull().ShouldContain("dismissed or committed, so nothing was saved");
        refused.Headers.Contains("HX-Location").ShouldBeTrue();
        afterRefusal.ShouldBe(1000m);
        Toast(saved).ShouldBe($"Saved Home from August {setup.Year}.");
        (await setup.RatesAsync())[7].ShouldBe(1200m);
    }

    [Test]
    public async Task AConditionalChangeOnANewTriggerStagesTheTriggerWithTheChangeAndOffersItToTheNextOne()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            setup.AdjustUrl("conditional"),
            [new("trigger", "new"), new("newName", "Bonus"), new("newMonth", "11"), new("kind", "amount"), new("value", "200")]);
        IReadOnlyList<ProposalChangeDto> changes = await setup.ChangesAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, setup.AdjustUrl("conditional", setup.Water))).DocumentAsync();
        IReadOnlyList<TriggerDto> whileStaged = await setup.TriggersAsync();
        (await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/{setup.Proposal}")).EnsureSuccessStatusCode();

        Toast(saved).ShouldBe("Staged a change on Rates once Bonus happens into New school.");
        changes.Select(c => c.Kind).ShouldBe([ProposalChangeKind.NewTrigger, ProposalChangeKind.ConditionalChange]);
        changes[0].Name.ShouldBe("Bonus");
        changes[0].Month.ShouldBe(11);
        changes[1].TriggerId.ShouldBe(changes[0].TriggerId);
        changes[1].Amount.ShouldBe(200m);
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-trigger")).Options.Select(o => o.TextContent.Trim()).ShouldContain($"Bonus, November {setup.Year}");
        whileStaged.Select(t => t.Name).ShouldBe(["New job"]);
        (await setup.TriggersAsync()).Select(t => t.Name).ShouldBe(["New job"]);
        ((await setup.LineAsync(setup.Rates)).ConditionalChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task ARefusedChangeOnANewTriggerLeavesNoTriggerAnywhere()
    {
        await using Setup setup = await SetupAsync();
        (await setup.Client.HtmxAsync(HttpMethod.Post, setup.AdjustUrl("percentage"), [new("rate", "10"), new("base", $"line:{setup.Water}")]))
            .EnsureSuccessStatusCode();
        await setup.WorkAsync(setup.Proposal);

        // A percentage line takes no change of its own, which the budget says after the new trigger is staged
        HttpResponseMessage refused = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            setup.AdjustUrl("conditional"),
            [new("trigger", "new"), new("newName", "Bonus"), new("newMonth", "11"), new("kind", "amount"), new("value", "200")]);
        IHtmlDocument form = await refused.DocumentAsync();
        HttpResponseMessage unnamed = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            setup.AdjustUrl("conditional", setup.Water),
            [new("trigger", "new"), new("newName", new string('x', 91)), new("newMonth", "11"), new("kind", "amount"), new("value", "200")]);
        IHtmlDocument page = await setup.PageAsync("&panel=triggers");

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-trigger")).Value.ShouldBe("new");
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-trigger")).Options.Select(o => o.TextContent.Trim()).ShouldNotContain($"Bonus, November {setup.Year}");
        ((IHtmlInputElement)form.ByTestId("adjust-conditional-new-name")).Value.ShouldBe("Bonus");
        unnamed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await setup.ChangesAsync()).ShouldBeEmpty();
        (await setup.TriggersAsync()).Select(t => t.Name).ShouldBe(["New job"]);
        page.QuerySelectorAll("[data-testid='budget-trigger']").Length.ShouldBe(1);
    }

    // ---- Triggers ----

    [Test]
    public async Task AddingATriggerStagesItAndTheListMarksItAsNew()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        HttpResponseMessage added = await setup.Client.HtmxAsync(HttpMethod.Post, setup.TriggersUrl, [new("name", " Bonus "), new("month", "8")]);
        HttpResponseMessage blank = await setup.Client.HtmxAsync(HttpMethod.Post, setup.TriggersUrl, [new("name", " "), new("month", "8")]);
        ProposalChangeDto change = (await setup.ChangesAsync()).ShouldHaveSingleItem();
        IElement bonus = TriggerRow(await setup.PageAsync("&panel=triggers"), "Bonus");
        IHtmlDocument proposals = await setup.PageAsync("&panel=proposals");

        Toast(added).ShouldBe("Staged Bonus into New school.");
        Raised(added, "budget-changed").ShouldBeTrue();
        blank.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        change.Kind.ShouldBe(ProposalChangeKind.NewTrigger);
        bonus.ByTestId("budget-trigger-proposed").TextContent.Trim().ShouldBe("New in the proposal");
        bonus.ByTestId("budget-trigger-month").TextContent.Trim().ShouldBe($"August {setup.Year}");
        bonus.FindByTestId("budget-trigger-edit").ShouldNotBeNull();
        bonus.FindByTestId("budget-trigger-realize").ShouldBeNull();
        proposals.ByTestId("budget-proposal-change-text").TextContent.Trim().ShouldBe("New trigger Bonus in August");
        (await setup.TriggersAsync()).Select(t => t.Name).ShouldBe(["New job"]);
    }

    [Test]
    public async Task ATriggerNewInTheProposalIsChangedInPlace()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        await setup.Client.HtmxAsync(HttpMethod.Post, setup.TriggersUrl, [new("name", "Bonus"), new("month", "8")]);
        string url = $"{setup.TriggersUrl}/{(await setup.ChangesAsync()).Single().TriggerId}";

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"{url}/edit")).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", "Big bonus"), new("month", "10")]);
        ProposalChangeDto change = (await setup.ChangesAsync()).ShouldHaveSingleItem();

        ((IHtmlInputElement)form.ByTestId("budget-trigger-edit-name")).Value.ShouldBe("Bonus");
        Toast(saved).ShouldBe("Staged Big bonus into New school.");
        change.Kind.ShouldBe(ProposalChangeKind.NewTrigger);
        change.Name.ShouldBe("Big bonus");
        change.Month.ShouldBe(10);
    }

    [Test]
    public async Task MovingAndRenamingATriggerIsStagedAndTheLineThatFollowsItMovesInTheProposalOnly()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddPlanChangeAsync("conditional");
        PlanDto before = await setup.PlanAsync();
        await setup.WorkAsync(setup.Proposal);
        string url = $"{setup.TriggersUrl}/{setup.Trigger}";

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", "Better job"), new("month", "11")]);
        ProposalChangeDto change = (await setup.ChangesAsync()).ShouldHaveSingleItem();
        IHtmlDocument page = await setup.PageAsync("&panel=triggers");
        IHtmlDocument row = await (await setup.Client.HtmxAsync(HttpMethod.Get, url)).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"{url}/edit")).DocumentAsync();
        IHtmlDocument proposals = await setup.PageAsync("&panel=proposals");

        Toast(saved).ShouldBe("Staged Better job into New school.");
        change.Kind.ShouldBe(ProposalChangeKind.TriggerChange);
        change.TriggerId.ShouldBe(setup.Trigger);
        change.Month.ShouldBe(11);
        change.Name.ShouldBe("Better job");
        foreach (IElement shown in new[] { page.ByTestId("budget-trigger"), row.ByTestId("budget-trigger") })
        {
            shown.ByTestId("budget-trigger-was-name").TextContent.ShouldBe("Was New job");
            shown.ByTestId("budget-trigger-was-month").TextContent.ShouldBe($"Was September {setup.Year}");
            shown.ByTestId("budget-trigger-month").TextContent.ShouldContain($"November {setup.Year}");
            shown.FindByTestId("budget-trigger-proposed").ShouldBeNull();
        }

        ((IHtmlSelectElement)form.ByTestId("budget-trigger-edit-month")).Value.ShouldBe("11");
        IElement[] amounts = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];
        Plain(amounts[8].ByTestId("budget-line-now").TextContent).ShouldContain("1 000.00");
        Plain(amounts[8].ByTestId("budget-line-was").TextContent).ShouldContain("1 100.00");
        amounts[10].FindByTestId("budget-line-now").ShouldBeNull();
        proposals.ByTestId("budget-proposal-change-text").TextContent.Trim().ShouldBe("New job: moves from September to November, renamed to Better job");
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        TriggerDto stored = (await setup.TriggersAsync()).ShouldHaveSingleItem();
        (stored.Name, stored.ExpectedMonth).ShouldBe(("New job", 9));
    }

    [Test]
    public async Task SettingATriggerBackToWhatThePlanHasTakesItsChangeOut()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        string url = $"{setup.TriggersUrl}/{setup.Trigger}";

        HttpResponseMessage nothing = await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", "New job"), new("month", "9")]);
        await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", "New job"), new("month", "11")]);
        ProposalChangeDto moved = (await setup.ChangesAsync()).ShouldHaveSingleItem();
        HttpResponseMessage back = await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", "New job"), new("month", "9")]);

        nothing.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await nothing.DocumentAsync()).ByTestId("budget-trigger-form-error").TextContent.ShouldContain("Nothing changed, so nothing was staged into New school.");
        moved.Name.ShouldBeNull();
        Toast(back).ShouldBe("New job is as the plan has it again.");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task ARefusedTriggerChangeStaysInTheFormAndStagesNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        string url = $"{setup.TriggersUrl}/{setup.Trigger}";

        HttpResponseMessage blank = await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", " "), new("month", "9")]);
        HttpResponseMessage frozen = await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", "New job"), new("month", "6")]);
        HttpResponseMessage gone = await setup.Client.HtmxAsync(HttpMethod.Put, $"{setup.TriggersUrl}/{Guid.NewGuid()}", [new("name", "New job"), new("month", "9")]);

        blank.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        frozen.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        gone.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(gone).ShouldBe("error");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    [Arguments("realize")]
    [Arguments("not-happened")]
    [Arguments("folded")]
    public async Task MarkingATriggerIsRefusedAndSaysWhy(string mark)
    {
        await using Setup setup = await SetupAsync();
        if (mark == "not-happened")
        {
            (await setup.Client.HtmxAsync(HttpMethod.Post, $"{setup.TriggersUrl}/{setup.Trigger}/realize")).EnsureSuccessStatusCode();
        }

        await setup.WorkAsync(setup.Proposal);
        IReadOnlyList<TriggerDto> before = await setup.TriggersAsync();

        HttpResponseMessage refused = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            mark == "folded" ? $"{setup.TriggersUrl}/folded/{Guid.NewGuid()}/not-happened" : $"{setup.TriggersUrl}/{setup.Trigger}/{mark}");

        refused.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(refused).ShouldBe("error");
        Toast(refused).ShouldBe("Marking a trigger records what happened, so it can't go into a proposal. Stop working on New school first.");
        Raised(refused, "budget-changed").ShouldBeFalse();
        (await setup.TriggersAsync()).ShouldBe(before);
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task ATriggerNewInASwitchedOnProposalIsListedButNotEditedFromThePlan()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);
        await setup.Client.HtmxAsync(HttpMethod.Post, setup.TriggersUrl, [new("name", "Bonus"), new("month", "8")]);
        await setup.Client.HtmxAsync(HttpMethod.Post, BudgetProposalsModel.SwitchUrl(setup.Year, setup.Proposal));
        await setup.Client.HtmxAsync(HttpMethod.Delete, BudgetProposalsModel.StopWorkUrl(setup.Year));

        IHtmlDocument page = await setup.PageAsync("&panel=triggers");

        page.FindByTestId("budget-work-banner").ShouldBeNull();
        TriggerRow(page, "Bonus").FindByTestId("budget-trigger-edit").ShouldBeNull();
        TriggerRow(page, "New job").FindByTestId("budget-trigger-edit").ShouldNotBeNull();
    }

    [Test]
    public async Task RenamingTheProposalBeingWorkedOnKeepsWorkingOnIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.WorkAsync(setup.Proposal);

        await setup.Client.HtmxAsync(HttpMethod.Put, $"/budgets/{setup.Year}/proposals/{setup.Proposal}", [new("name", "Big school")]);
        IHtmlDocument page = await setup.PageAsync("&panel=proposals");

        page.ByTestId("budget-work-banner").TextContent.ShouldContain("Working on Big school");
        Row(page, "Big school").GetAttribute("data-working").ShouldBe("true");
    }

    // ---- Helpers ----

    private static IElement Row(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-proposal']")
            .Single(row => row.ByTestId("budget-proposal-name").TextContent.Trim() == name);

    private static IElement TriggerRow(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-trigger']")
            .Single(row => row.ByTestId("budget-trigger-name").TextContent.Trim() == name);

    private static IElement LineRow(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-line-row']")
            .Single(row => row.ByTestId("budget-line-name").TextContent.Trim() == name);

    // Amounts are grouped with a non-breaking space; compare them with plain ones
    private static string Plain(string text) => text.Replace('\u00A0', ' ').Replace('\u202F', ' ');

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

    // A budget with a Home category: Rates, a fixed line planning 1 000.00 from July; Water, 300.00 from July; Service,
    // an event line; a New job trigger in September; and an empty proposal, New school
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
            displayName: "Work Member");

        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home", null), Cancellation);
        category.EnsureSuccessStatusCode();
        Guid categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!.Id;

        async Task<Guid> LineAsync(string name, LineType type)
        {
            HttpResponseMessage line = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(categoryId, name, LineDirection.Expense, type, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                Cancellation);
            line.EnsureSuccessStatusCode();
            return (await line.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
        }

        Guid rates = await LineAsync("Rates", LineType.Fixed);
        Guid water = await LineAsync("Water", LineType.Fixed);
        Guid service = await LineAsync("Service", LineType.Event);
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(7, [new LineAmountDto(rates, 1000m), new LineAmountDto(water, 300m)]),
            Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage trigger = await client.PostAsJsonAsync($"/api/budgets/{year}/triggers", new AddTriggerRequest("New job", 9), Cancellation);
        trigger.EnsureSuccessStatusCode();
        HttpResponseMessage proposal = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest("New school"), Cancellation);
        proposal.EnsureSuccessStatusCode();

        return new Setup(
            factory,
            client,
            year,
            categoryId,
            rates,
            water,
            service,
            (await trigger.Content.ReadFromJsonAsync<TriggerDto>(Cancellation))!.Id,
            (await proposal.Content.ReadFromJsonAsync<ProposalDto>(Cancellation))!.Id,
            member.Id.Value);
    }

    private sealed class Setup(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year,
        Guid category,
        Guid rates,
        Guid water,
        Guid service,
        Guid trigger,
        Guid proposal,
        Guid member) : IAsyncDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public PostgresTestWebApplicationFactory Factory => factory;

        public HttpClient Client => client;

        public int Year => year;

        public Guid Category => category;

        public Guid Rates => rates;

        public Guid Water => water;

        public Guid Service => service;

        public Guid Trigger => trigger;

        public Guid Proposal => proposal;

        public Guid Member => member;

        public async Task<(Guid Id, string Name)> AddRentalUnitAsync()
        {
            string name = $"Unit {Guid.NewGuid():N}";
            HttpResponseMessage unit = await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest(name), Cancellation);
            unit.EnsureSuccessStatusCode();
            return ((await unit.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation))!.Id, name);
        }

        // Adds a change of a kind to the plan, and answers the address of the Adjust panel's button that removes it
        public async Task<string> AddPlanChangeAsync(string kind)
        {
            switch (kind)
            {
                case "override":
                    (await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{rates}/overrides/9", new OverrideRequest(1800m), Cancellation)).EnsureSuccessStatusCode();
                    return AdjustUrl("one-month/9");
                case "yearly":
                    HttpResponseMessage yearly = await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{rates}/yearly-changes", new YearlyChangeRequest(9, 10m, null), Cancellation);
                    yearly.EnsureSuccessStatusCode();
                    return AdjustUrl($"yearly/{(await yearly.Content.ReadFromJsonAsync<YearlyChangeDto>(Json, Cancellation))!.Id}");
                case "seasonal":
                    HttpResponseMessage seasonal = await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{rates}/seasonal-variations", new SeasonalVariationRequest([12], 10m, null), Cancellation);
                    seasonal.EnsureSuccessStatusCode();
                    return AdjustUrl($"seasonal/{(await seasonal.Content.ReadFromJsonAsync<SeasonalVariationDto>(Json, Cancellation))!.Id}");
                case "conditional":
                    HttpResponseMessage conditional = await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{rates}/conditional-changes", new ConditionalChangeRequest(trigger, 10m, null), Cancellation);
                    conditional.EnsureSuccessStatusCode();
                    return AdjustUrl($"conditional/{(await conditional.Content.ReadFromJsonAsync<ConditionalChangeDto>(Json, Cancellation))!.Id}");
                default:
                    (await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{service}/event-amounts/10", new EventAmountRequest(2400m), Cancellation)).EnsureSuccessStatusCode();
                    return AdjustUrl("event-amounts/10", service);
            }
        }

        public async Task<Guid> AddMemberAsync(string name) =>
            (await UserApiTestData.ProvisionUserAsync(
                factory.Services,
                externalId: $"external-{Guid.NewGuid():N}",
                email: $"member-{Guid.NewGuid():N}@menlo.app",
                displayName: name)).Id.Value;

        public string AdjustUrl(string kind, Guid? line = null) => $"/budgets/{year}/lines/{line ?? rates}/adjust/{kind}";

        // The Adjust form that lists the change a remove address is for
        public async Task<IHtmlDocument> FormAsync(string removeUrl) =>
            await (await client.HtmxAsync(HttpMethod.Get, removeUrl[..removeUrl.LastIndexOf('/')])).DocumentAsync();

        public string TriggersUrl => $"/budgets/{year}/triggers";

        // The plan's triggers, never previewed
        public async Task<IReadOnlyList<TriggerDto>> TriggersAsync() =>
            (await client.GetFromJsonAsync<IReadOnlyList<TriggerDto>>($"/api/budgets/{year}/triggers", Json, Cancellation))!;

        public async Task<IHtmlDocument> PageAsync(string query = "") =>
            await (await client.GetAsync($"/budgets?year={year}{query}&open=all", Cancellation)).DocumentAsync();

        public Task<HttpResponseMessage> WorkAsync(Guid proposalId) =>
            client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/proposals/{proposalId}/work");

        public async Task<ProposalDto> AddProposalAsync(string name)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest(name), Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation))!;
        }

        public async Task<ProposalChangeDto> StageNewLineAsync(string name)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/proposals/{proposal}/changes",
                new StageProposalChangeRequest(
                    ProposalChangeKind.NewLine,
                    Line: new AddLineRequest(category, name, LineDirection.Expense, LineType.Fixed, [new PayerDto(member, 100)], new BeneficiaryDto(Household: true))),
                Json,
                Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation))!;
        }

        public async Task StageAsync(StageProposalChangeRequest request) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/proposals/{proposal}/changes", request, Json, Cancellation)).EnsureSuccessStatusCode();

        // The stored plan, never previewed
        public async Task<PlanDto> PlanAsync() =>
            (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Json, Cancellation))!;

        public async Task<PlanLineDto> LineAsync(Guid lineId) =>
            (await PlanAsync()).Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId);

        public async Task<IReadOnlyList<decimal>> RatesAsync() => (await LineAsync(rates)).Months;

        public async Task<IReadOnlyList<ProposalChangeDto>> ChangesAsync() =>
            (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>($"/api/budgets/{year}/proposals", Json, Cancellation))!
                .Single(p => p.Id == proposal).Changes ?? [];

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

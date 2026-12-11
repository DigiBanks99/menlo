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
/// The Adjust panel's "Once something happens" form: picking or adding a trigger, then the change, against a real
/// PostgreSQL database. The current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetAdjustConditionalPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static string Url(Setup setup) => $"/budgets/{setup.Year}/lines/{setup.Line}/adjust/conditional";

    private static KeyValuePair<string, string>[] Form(string trigger, string kind, string value, string? newName = null, string? newMonth = null) =>
        [new("trigger", trigger), new("newName", newName ?? string.Empty), new("newMonth", newMonth ?? "9"), new("kind", kind), new("value", value)];

    [Test]
    public async Task TheAdjustPanelOffersOnceSomethingHappensAndItsFormListsTheTriggers()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto school = await setup.AddTriggerAsync("New school", 10);
        TriggerDto job = await setup.AddTriggerAsync("New job", 8);

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Line}/adjust")).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();

        IElement action = panel.ByTestId("adjust-action-conditional");
        action.TextContent.Trim().ShouldBe("Once something happens");
        action.GetAttribute("hx-get").ShouldBe(Url(setup));
        action.GetAttribute("hx-target").ShouldBe("#budget-adjust-slot");
        form.ByTestId("budget-adjust-conditional-form").GetAttribute("hx-post").ShouldBe(Url(setup));
        IHtmlSelectElement trigger = (IHtmlSelectElement)form.ByTestId("adjust-conditional-trigger");
        trigger.Options.Select(o => o.Value).ShouldBe([job.Id.ToString(), school.Id.ToString(), "new"]);
        trigger.Options.Select(o => o.Text).ShouldBe([$"New job, August {setup.Year}", $"New school, October {setup.Year}", "A new trigger"]);
        trigger.Value.ShouldBe(job.Id.ToString());
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-new-month")).Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-kind")).Options.Select(o => o.Value).ShouldBe(["percent", "amount"]);
        ((IHtmlInputElement)form.ByTestId("adjust-conditional-new-name")).Value.ShouldBeEmpty();
        ((IHtmlInputElement)form.ByTestId("adjust-conditional-value")).Value.ShouldBeEmpty();
        form.FindByTestId("adjust-conditional-changes").ShouldBeNull();
        form.FindByTestId("budget-adjust-form-error").ShouldBeNull();
        form.FindByTestId("budget-adjust-form-message").ShouldBeNull();
        form.ByTestId("adjust-save").ShouldNotBeNull();
    }

    [Test]
    public async Task AYearWithNoTriggersOffersOnlyANewOne()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();

        IHtmlSelectElement trigger = (IHtmlSelectElement)form.ByTestId("adjust-conditional-trigger");
        trigger.Options.Select(o => o.Value).ShouldBe(["new"]);
        trigger.Value.ShouldBe("new");
    }

    [Test]
    public async Task ATriggerThatHasHappenedIsLabelledAndAnEventLineDoesNotOfferTheAction()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto bonus = await setup.AddTriggerAsync("Bonus", 9);
        (await setup.Client.PostAsync($"/api/budgets/{setup.Year}/triggers/{bonus.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();
        await using Setup events = await SetupAsync(lineType: LineType.Event);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();
        IHtmlDocument panel = await (await events.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{events.Year}/lines/{events.Line}/adjust")).DocumentAsync();

        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-trigger")).Options[0].Text.ShouldBe($"Bonus, September {setup.Year} (happened)");
        panel.FindByTestId("adjust-action-conditional").ShouldBeNull();
    }

    [Test]
    public async Task AMemberTiesAChangeToAnExistingTriggerAndTheGridShowsTheCLetterFromItsMonth()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        TriggerDto job = await setup.AddTriggerAsync("New job", 9);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form(job.Id.ToString(), "percent", "10"));
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Saved a change on Rates once New job happens.");
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[7].ShouldBe(2000m); // August is before the trigger's month
        line.Months[8].ShouldBe(2200m);
        line.Months[11].ShouldBe(2200m);
        line.ConditionalChanges!.Single().TriggerId.ShouldBe(job.Id);
        page.QuerySelectorAll("[data-testid='budget-line-layers']").Select(e => e.TextContent.Trim()).ShouldAllBe(t => t.Contains('C'));
        page.QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(4); // September to December only
        (await setup.TriggersAsync()).Count.ShouldBe(1);
    }

    [Test]
    public async Task AMemberAddsANewTriggerAndTiesAnAmountToItInOneSave()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            Url(setup),
            Form("new", "amount", "-1 150,50", newName: "  New school  ", newMonth: "10"));
        IReadOnlyList<TriggerDto> madeTriggers = await setup.TriggersAsync();
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Saved a change on Rates once New school happens.");
        TriggerDto made = madeTriggers.Single();
        made.Name.ShouldBe("New school");
        made.ExpectedMonth.ShouldBe(10);
        line.Months[8].ShouldBe(2000m);
        line.Months[9].ShouldBe(849.5m);
        line.ConditionalChanges!.Single().TriggerId.ShouldBe(made.Id);
        line.ConditionalChanges!.Single().Amount.ShouldBe(-1150.5m);
        line.ConditionalChanges!.Single().Percent.ShouldBeNull();
    }

    [Test]
    public async Task MovingTheTriggerMovesTheChange()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        TriggerDto job = await setup.AddTriggerAsync("New job", 9);
        (await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form(job.Id.ToString(), "percent", "10"))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await setup.Client.PatchAsJsonAsync($"/api/budgets/{setup.Year}/triggers/{job.Id}", new UpdateTriggerRequest(null, 11), Cancellation)).EnsureSuccessStatusCode();
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();

        line.Months[8].ShouldBe(2000m);
        line.Months[9].ShouldBe(2000m);
        line.Months[10].ShouldBe(2200m);
        form.ByTestId("adjust-conditional-change-trigger").TextContent.ShouldBe($"once New job happens, expected November {setup.Year}");
    }

    [Test]
    public async Task TheFormListsEachChangeWithItsRateAndTriggerAndARemoveButton()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        TriggerDto job = await setup.AddTriggerAsync("New job", 8);
        TriggerDto school = await setup.AddTriggerAsync("<b>New school</b>", 10);
        await setup.AddChangeAsync(job.Id, percent: 10m);
        await setup.AddChangeAsync(school.Id, amount: -150m);
        Guid first = (await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges![0].Id;

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();

        IElement[] items = [.. form.QuerySelectorAll("[data-testid='adjust-conditional-change']")];
        items.Length.ShouldBe(2);
        items[0].ByTestId("adjust-conditional-change-rate").TextContent.ShouldBe("+10%");
        items[0].ByTestId("adjust-conditional-change-trigger").TextContent.ShouldBe($"once New job happens, expected August {setup.Year}");
        items[1].ByTestId("adjust-conditional-change-rate").TextContent.ShouldBe("−R\u00a0150.00");
        items[1].ByTestId("adjust-conditional-change-trigger").TextContent.ShouldBe($"once <b>New school</b> happens, expected October {setup.Year}");
        items[1].QuerySelector("b").ShouldBeNull(); // a name is text, never markup
        IElement remove = items[0].ByTestId("adjust-conditional-change-remove");
        remove.GetAttribute("hx-delete").ShouldBe($"{Url(setup)}/{first}");
        remove.GetAttribute("aria-label").ShouldBe("Remove the change that follows New job");
        form.ByTestId("adjust-conditional-changes").GetAttribute("aria-label").ShouldBe("Changes that follow a trigger on this line");
    }

    [Test]
    public async Task TheFormListsChangesByTheMonthTheirTriggerIsExpectedInWhateverOrderTheyWereAdded()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        TriggerDto late = await setup.AddTriggerAsync("Late", 11);
        TriggerDto early = await setup.AddTriggerAsync("Early", 8);
        await setup.AddChangeAsync(late.Id, amount: -150m);
        await setup.AddChangeAsync(early.Id, percent: 10m);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();

        IElement[] items = [.. form.QuerySelectorAll("[data-testid='adjust-conditional-change']")];
        items.Select(i => i.ByTestId("adjust-conditional-change-rate").TextContent).ShouldBe(["+10%", "−R\u00a0150.00"]);
        line.ConditionalChanges!.Select(c => c.TriggerId).ShouldBe([early.Id, late.Id]);
    }

    [Test]
    public async Task RemovingAChangeRestoresTheBaselineAndTheGridRemovesTheLetterButTheTriggerStays()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        TriggerDto job = await setup.AddTriggerAsync("New job", 9);
        await setup.AddChangeAsync(job.Id, percent: 10m);
        Guid change = (await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges!.Single().Id;

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{Url(setup)}/{change}");
        PlanLineDto line = (await setup.PlanAsync()).Categories.Single().Lines.Single();
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();
        using JsonDocument triggers = JsonDocument.Parse(removed.Triggers());

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Removed the change on Rates that follows a trigger.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        line.Months[8].ShouldBe(2000m);
        page.QuerySelectorAll("[data-testid='budget-line-layers']").Length.ShouldBe(0);
        form.FindByTestId("adjust-conditional-changes").ShouldBeNull();
        (await setup.TriggersAsync()).Single().Id.ShouldBe(job.Id);
    }

    [Test]
    public async Task ARemovedChangeCannotBeRemovedAgainAndAnUnknownOneChangesNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        TriggerDto job = await setup.AddTriggerAsync("New job", 9);
        await setup.AddChangeAsync(job.Id, percent: 10m);
        Guid change = (await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges!.Single().Id;
        await setup.Client.HtmxAsync(HttpMethod.Delete, $"{Url(setup)}/{change}");

        HttpResponseMessage again = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{Url(setup)}/{change}");
        HttpResponseMessage unknown = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{Url(setup)}/{Guid.NewGuid()}");

        AssertGone(again);
        AssertGone(unknown);
        (await setup.PlanAsync()).Categories.Single().Lines.Single().Months[8].ShouldBe(2000m);
    }

    [Test]
    public async Task ABadTriggerKindAndValueAreRefusedOnTheirFieldsAndNothingIsSaved()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto job = await setup.AddTriggerAsync("New job", 9);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form("not-a-trigger", "fraction", "lots"));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-conditional-trigger").TextContent.ShouldContain("Choose what has to happen, or add a new trigger.");
        form.ByTestId("error-adjust-conditional-kind").TextContent.ShouldContain("Choose whether the change is a percentage or an amount.");
        form.ByTestId("error-adjust-conditional-value").TextContent.ShouldContain("Enter an amount in rand");
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-trigger")).Value.ShouldBe(job.Id.ToString());
        ((IHtmlInputElement)form.ByTestId("adjust-conditional-value")).Value.ShouldBe("lots");
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-kind")).Value.ShouldBe("percent");
        NoChanges((await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges);
    }

    [Test]
    public async Task AMissingTriggerKindAndValueAreRefused()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), []);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-conditional-trigger").TextContent.ShouldContain("Choose what has to happen");
        form.ByTestId("error-adjust-conditional-kind").TextContent.ShouldContain("Choose whether");
        form.ByTestId("error-adjust-conditional-value").TextContent.ShouldContain("Enter an amount in rand");
        (await setup.TriggersAsync()).ShouldBeEmpty();
        NoChanges((await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges);
    }

    [Test]
    public async Task ATriggerThatDoesNotExistIsRefusedAndNothingIsSaved()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddTriggerAsync("New job", 9);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form(Guid.NewGuid().ToString(), "percent", "10"));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-conditional-trigger").TextContent.ShouldContain("Choose what has to happen");
        NoChanges((await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges);
    }

    [Test]
    public async Task APercentageBelowMinusOneHundredIsRefusedAndKeepsWhatWasTypedWithoutMakingTheNewTrigger()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            Url(setup),
            Form("new", "percent", "-101", newName: "New job", newMonth: "10"));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-conditional-value").TextContent.ShouldContain("A percentage can't be below -100");
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-trigger")).Value.ShouldBe("new");
        ((IHtmlInputElement)form.ByTestId("adjust-conditional-new-name")).Value.ShouldBe("New job");
        ((IHtmlSelectElement)form.ByTestId("adjust-conditional-new-month")).Value.ShouldBe("10");
        ((IHtmlInputElement)form.ByTestId("adjust-conditional-value")).Value.ShouldBe("-101");
        (await setup.TriggersAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task ANewTriggerWithoutANameOrWithABadMonthIsRefusedAndMakesNothing()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage blank = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form("new", "percent", "10", newName: "   ", newMonth: "10"));
        HttpResponseMessage badMonth = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form("new", "percent", "10", newName: "New job", newMonth: "soon"));
        IHtmlDocument blankForm = await blank.DocumentAsync();
        IHtmlDocument badMonthForm = await badMonth.DocumentAsync();

        blank.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        blankForm.ByTestId("error-adjust-conditional-new-name").TextContent.ShouldContain("Name the trigger");
        ((IHtmlSelectElement)blankForm.ByTestId("adjust-conditional-new-month")).Value.ShouldBe("10");
        badMonth.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        badMonthForm.ByTestId("error-adjust-conditional-new-month").TextContent.ShouldContain("Choose the month it is expected in.");
        ((IHtmlInputElement)badMonthForm.ByTestId("adjust-conditional-new-name")).Value.ShouldBe("New job");
        (await setup.TriggersAsync()).ShouldBeEmpty();
        NoChanges((await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges);
    }

    [Test]
    public async Task ANewTriggerNamedTooLongOrInAFrozenMonthIsRefusedOnItsFieldAndMakesNothing()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage tooLong = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form("new", "percent", "10", newName: new string('x', 91), newMonth: "9"));
        HttpResponseMessage frozen = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form("new", "percent", "10", newName: "New job", newMonth: "3"));
        IHtmlDocument tooLongForm = await tooLong.DocumentAsync();
        IHtmlDocument frozenForm = await frozen.DocumentAsync();

        tooLong.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        tooLongForm.ByTestId("error-adjust-conditional-new-name").TextContent.ShouldContain("at most 90 characters");
        frozen.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        frozenForm.ByTestId("error-adjust-conditional-new-month").TextContent.ShouldContain("current month or a later one");
        ((IHtmlSelectElement)frozenForm.ByTestId("adjust-conditional-new-month")).Options.Select(o => o.Value).ShouldNotContain("3");
        (await setup.TriggersAsync()).ShouldBeEmpty();
        NoChanges((await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges);
    }

    [Test]
    public async Task ANewTriggersFieldsAreNotCheckedWhenAnExistingTriggerIsPicked()
    {
        await using Setup setup = await SetupAsync();
        await setup.CommitAsync(7, 2000m);
        TriggerDto job = await setup.AddTriggerAsync("New job", 9);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form(job.Id.ToString(), "percent", "10", newName: string.Empty, newMonth: "soon"));

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await setup.TriggersAsync()).Single().Id.ShouldBe(job.Id);
    }

    [Test]
    public async Task AFormErrorAsksForAnAlertAndAFormValueIsNeverMarkup()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            Url(setup),
            Form("new", "percent", "x", newName: "\"><script>alert(1)</script>", newMonth: "9"));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.QuerySelector("script").ShouldBeNull();
        ((IHtmlInputElement)form.ByTestId("adjust-conditional-new-name")).Value.ShouldBe("\"><script>alert(1)</script>");
    }

    [Test]
    public async Task AFrozenYearOffersNoFieldNoSaveAndRefusesANewTrigger()
    {
        await using Setup setup = await SetupAsync(currentYearOffset: 1);

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();
        HttpResponseMessage saved = await setup.Client.HtmxAsync(HttpMethod.Post, Url(setup), Form("new", "percent", "10", newName: "New job", newMonth: "9"));

        form.ByTestId("budget-adjust-form-message").TextContent.ShouldContain("frozen");
        form.FindByTestId("adjust-save").ShouldBeNull();
        form.FindByTestId("adjust-conditional-trigger").ShouldBeNull();
        form.FindByTestId("adjust-conditional-new-name").ShouldBeNull();
        form.FindByTestId("adjust-conditional-new-month").ShouldBeNull();
        form.FindByTestId("adjust-conditional-value").ShouldBeNull();
        saved.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await setup.TriggersAsync()).ShouldBeEmpty();
        NoChanges((await setup.PlanAsync()).Categories.Single().Lines.Single().ConditionalChanges);
    }

    [Test]
    public async Task AMissingLineCannotOpenSaveOrRemoveAChange()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/conditional";

        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Get, url));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Post, url, Form("new", "percent", "10", newName: "New job")));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"{url}/{Guid.NewGuid()}"));
        (await setup.TriggersAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task AYearWithNoBudgetCannotOpenSaveOrRemoveAChange()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year + 5000}/lines/{setup.Line}/adjust/conditional";

        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Get, url));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Post, url, Form("new", "percent", "10", newName: "New job")));
        AssertGone(await setup.Client.HtmxAsync(HttpMethod.Delete, $"{url}/{Guid.NewGuid()}"));
    }

    [Test]
    public async Task ATriggerWithChangesCannotBeDeletedWhileTheFormStillListsThem()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto job = await setup.AddTriggerAsync("New job", 9);
        await setup.AddChangeAsync(job.Id, percent: 10m);

        HttpResponseMessage deleted = await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/triggers/{job.Id}", Cancellation);
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, Url(setup))).DocumentAsync();

        deleted.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        form.QuerySelectorAll("[data-testid='adjust-conditional-change']").Length.ShouldBe(1);
    }

    private static void NoChanges(IReadOnlyList<ConditionalChangeDto>? changes) => (changes ?? []).ShouldBeEmpty();

    private static void AssertGone(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldNotBeNullOrEmpty();
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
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
            displayName: "Conditional Member");

        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home", null), Cancellation);
        category.EnsureSuccessStatusCode();
        Guid categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!.Id;
        HttpResponseMessage line = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(categoryId, "Rates", LineDirection.Expense, lineType, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        line.EnsureSuccessStatusCode();
        return new Setup(factory, client, year, (await line.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id);
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year, Guid line) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public Guid Line => line;

        public async Task<PlanDto> PlanAsync() =>
            (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;

        public async Task<IReadOnlyList<TriggerDto>> TriggersAsync() =>
            (await client.GetFromJsonAsync<List<TriggerDto>>($"/api/budgets/{year}/triggers", Cancellation))!;

        public async Task CommitAsync(int fromMonth, decimal amount) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/commits", new CommitRequest(fromMonth, [new LineAmountDto(line, amount)]), Cancellation)).EnsureSuccessStatusCode();

        public async Task<TriggerDto> AddTriggerAsync(string name, int month)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/triggers", new AddTriggerRequest(name, month), Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<TriggerDto>(Cancellation))!;
        }

        public async Task AddChangeAsync(Guid trigger, decimal? percent = null, decimal? amount = null) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{line}/conditional-changes", new ConditionalChangeRequest(trigger, percent, amount), Cancellation)).EnsureSuccessStatusCode();

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

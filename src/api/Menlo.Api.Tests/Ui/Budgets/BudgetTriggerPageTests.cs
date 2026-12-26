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
/// The side rail's Triggers section: listing a year's triggers, adding one, renaming or moving it, and marking it as
/// happened, against a real PostgreSQL database. The current month is July unless a test moves the clock.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetTriggerPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset At(int year, int month) => new(year, month, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task TheTriggersIconOpensTheSection()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        page.ByTestId("budget-rail-triggers").GetAttribute("aria-expanded").ShouldBe("true");
        page.ByTestId("budget-rail-panel").ByTestId("budget-triggers").ShouldNotBeNull();
    }

    [Test]
    public async Task TheSectionListsTheTriggersEarliestMonthFirst()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("New school", 10);
        await setup.AddAsync("New job", 8);
        TriggerDto happened = await setup.AddAsync("Bonus", 9);
        (await setup.Client.PostAsync($"/api/budgets/{setup.Year}/triggers/{happened.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();
        IElement[] rows = [.. page.ByTestId("budget-triggers-list").QuerySelectorAll("[data-testid='budget-trigger']")];

        rows.Select(r => r.ByTestId("budget-trigger-name").TextContent.Trim()).ShouldBe(["New job", "Bonus", "New school"]);
        rows.Select(r => r.ByTestId("budget-trigger-month").TextContent.Trim()).ShouldBe(
            [$"August {setup.Year}", $"September {setup.Year}", $"October {setup.Year}"]);
        rows.Select(r => r.ByTestId("budget-trigger-state").TextContent.Trim()).ShouldBe(["Expected", "Happened", "Expected"]);
        page.FindByTestId("budget-triggers-empty").ShouldBeNull();
    }

    [Test]
    public async Task ATriggerStillExpectedHasEditAndHappenedButtons()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New job", 9);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();
        IElement row = page.ByTestId("budget-trigger");
        IElement edit = row.ByTestId("budget-trigger-edit");
        IElement realize = row.ByTestId("budget-trigger-realize");

        edit.GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/triggers/{trigger.Id}/edit");
        edit.GetAttribute("aria-label").ShouldBe("Edit New job");
        edit.GetAttribute("hx-target").ShouldBe("closest li");
        realize.GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/triggers/{trigger.Id}/realize");
        realize.GetAttribute("aria-label").ShouldBe("Mark New job as happened");
    }

    [Test]
    public async Task ATriggerThatHappenedHasNotHappenedInPlaceOfEditAndHappened()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New job", 9);
        (await setup.Client.PostAsync($"/api/budgets/{setup.Year}/triggers/{trigger.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();
        IElement row = page.ByTestId("budget-trigger");
        IElement notHappened = row.ByTestId("budget-trigger-not-happened");

        row.ByTestId("budget-trigger-state").TextContent.Trim().ShouldBe("Happened");
        row.FindByTestId("budget-trigger-edit").ShouldBeNull();
        row.FindByTestId("budget-trigger-realize").ShouldBeNull();
        notHappened.GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/triggers/{trigger.Id}/not-happened");
        notHappened.GetAttribute("hx-swap").ShouldBe("none");
        notHappened.GetAttribute("aria-label").ShouldBe("Not happened");
    }

    [Test]
    public async Task ATriggerStillExpectedHasNoNotHappenedButton()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("New job", 9);

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        page.ByTestId("budget-trigger").FindByTestId("budget-trigger-not-happened").ShouldBeNull();
    }

    [Test]
    public async Task ATriggerOfAnEarlierYearShowsNoNotHappenedButton()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New job", 9);
        (await setup.Client.PostAsync($"/api/budgets/{setup.Year}/triggers/{trigger.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();
        await using Setup later = await setup.AtAsync(2, yearsLater: 1);

        IHtmlDocument page = await (await later.Client.GetAsync($"/budgets?year={later.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();
        IElement row = page.ByTestId("budget-trigger");

        row.ByTestId("budget-trigger-state").TextContent.Trim().ShouldBe("Happened");
        row.FindByTestId("budget-trigger-not-happened").ShouldBeNull();
    }

    [Test]
    public async Task ATriggerExpectedInAMonthThatHasPassedIsMarkedOverdue()
    {
        await using Setup march = await SetupAsync(3);
        await march.AddAsync("New job", 5);
        await using Setup july = await march.AtAsync(7);

        IHtmlDocument page = await (await july.Client.GetAsync($"/budgets?year={july.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        page.ByTestId("budget-trigger-state").TextContent.Trim().ShouldBe("Overdue");
        page.ByTestId("budget-trigger").GetAttribute("data-state").ShouldBe("overdue");
    }

    [Test]
    public async Task AYearWithNoTriggersSaysSoAndStillOffersTheForm()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        page.ByTestId("budget-triggers-empty").TextContent.ShouldContain("No triggers yet");
        page.FindByTestId("budget-triggers-list").ShouldBeNull();
        page.FindByTestId("budget-trigger").ShouldBeNull();
        IHtmlSelectElement month = (IHtmlSelectElement)page.ByTestId("budget-trigger-month-input");
        month.Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        page.ByTestId("budget-trigger-add").ShouldNotBeNull();
    }

    [Test]
    public async Task TheTriggersAreNotListedWhileTheSectionIsClosedOrAnotherIsOpen()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("New job", 9);

        IHtmlDocument closed = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument other = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=key&open=all", Cancellation)).DocumentAsync();

        closed.FindByTestId("budget-triggers").ShouldBeNull();
        closed.FindByTestId("budget-trigger").ShouldBeNull();
        other.FindByTestId("budget-triggers").ShouldBeNull();
        other.FindByTestId("budget-trigger").ShouldBeNull();
    }

    [Test]
    public async Task AYearWithNoBudgetShowsNoTriggers()
    {
        await using Setup setup = await SetupAsync();
        int noBudget = TestYears.Next();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={noBudget}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-create-offer").ShouldNotBeNull();
        page.FindByTestId("budget-triggers").ShouldBeNull();
        page.FindByTestId("budget-trigger-add-form").ShouldBeNull();
    }

    [Test]
    public async Task AYearWhoseMonthsHaveAllPassedCannotHaveATriggerAdded()
    {
        await using Setup past = await SetupAsync(7);
        await using Setup later = await past.AtAsync(2, yearsLater: 1);

        IHtmlDocument page = await (await later.Client.GetAsync($"/budgets?year={later.Year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        page.ByTestId("budget-trigger-form-message").TextContent.ShouldContain("has passed");
        page.FindByTestId("budget-trigger-add").ShouldBeNull();
        page.FindByTestId("budget-trigger-name-input").ShouldBeNull();
    }

    [Test]
    public async Task AMemberAddsATrigger()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage added = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/triggers", [new("name", " New school "), new("month", "9")]);
        TriggerDto trigger = (await setup.ListAsync()).Single();
        using JsonDocument triggers = JsonDocument.Parse(added.Triggers());

        added.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Added New school.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        trigger.ShouldSatisfyAllConditions(
            t => t.Name.ShouldBe("New school"),
            t => t.ExpectedMonth.ShouldBe(9),
            t => t.State.ShouldBe(TriggerState.Expected));
    }

    [Test]
    [Arguments("", "9", "name", "A trigger needs a name")]
    [Arguments("   ", "9", "name", "A trigger needs a name")]
    [Arguments("New school", "3", "month", "current month or a later one")]
    [Arguments("New school", "soon", "month", "Choose the month")]
    [Arguments("New school", "13", "month", "Choose the month")]
    [Arguments("New school", "", "month", "Choose the month")]
    public async Task TheAddFormRefusesABadNameOrMonthAndAddsNothing(string name, string month, string field, string message)
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/triggers", [new("name", name), new("month", month)]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.QuerySelector("form")!.GetAttribute("data-testid").ShouldBe("budget-trigger-add-form");
        form.QuerySelector($"[name='{field}']")!.ClosestFieldError().ShouldContain(message);
        ((IHtmlInputElement)form.ByTestId("budget-trigger-name-input")).Value.ShouldBe(name);
        (await setup.ListAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheAddFormRefusesANameThatIsTooLong()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/triggers", [new("name", new string('x', Trigger.MaxNameLength + 1)), new("month", "9")]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.QuerySelector("[name='name']")!.ClosestFieldError().ShouldContain("at most 90 characters");
        (await setup.ListAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheAddFormKeepsTheMonthChosenWhenTheNameIsRefused()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument form = await (await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/triggers", [new("name", ""), new("month", "11")])).DocumentAsync();

        ((IHtmlSelectElement)form.ByTestId("budget-trigger-month-input")).Value.ShouldBe("11");
    }

    [Test]
    public async Task AddingToAYearWithNoBudgetIsRefusedWithoutCreatingOne()
    {
        await using Setup setup = await SetupAsync();
        int noBudget = TestYears.Next();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{noBudget}/triggers", [new("name", "New school"), new("month", "9")]);
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
        (await setup.Client.GetAsync($"/api/budgets/{noBudget}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheEditFormReplacesTheRowWithTheTriggersValues()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New school", 9);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/triggers/{trigger.Id}/edit");
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        form.QuerySelector("li form")!.GetAttribute("hx-put").ShouldBe($"/budgets/{setup.Year}/triggers/{trigger.Id}");
        ((IHtmlInputElement)form.ByTestId("budget-trigger-edit-name")).Value.ShouldBe("New school");
        IHtmlSelectElement month = (IHtmlSelectElement)form.ByTestId("budget-trigger-edit-month");
        month.Value.ShouldBe("9");
        month.Options.Select(o => o.Value).ShouldBe(["7", "8", "9", "10", "11", "12"]);
        form.ByTestId("budget-trigger-edit-cancel").GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/triggers/{trigger.Id}");
    }

    [Test]
    public async Task CancellingBringsBackTheRow()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New school", 9);

        IHtmlDocument row = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/triggers/{trigger.Id}")).DocumentAsync();

        row.ByTestId("budget-trigger-name").TextContent.Trim().ShouldBe("New school");
        row.FindByTestId("budget-trigger-edit-form").ShouldBeNull();
    }

    [Test]
    public async Task AMemberRenamesAndMovesATrigger()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New school", 9);

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Put, $"/budgets/{setup.Year}/triggers/{trigger.Id}", [new("name", "Big school"), new("month", "11")]);
        TriggerDto after = (await setup.ListAsync()).Single();
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Saved Big school.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        after.ShouldSatisfyAllConditions(t => t.Name.ShouldBe("Big school"), t => t.ExpectedMonth.ShouldBe(11));
    }

    [Test]
    public async Task RenamingATriggerOverdueKeepsItsMonth()
    {
        await using Setup march = await SetupAsync(3);
        TriggerDto trigger = await march.AddAsync("New job", 5);
        await using Setup july = await march.AtAsync(7);

        HttpResponseMessage saved = await july.Client.HtmxAsync(
            HttpMethod.Put, $"/budgets/{july.Year}/triggers/{trigger.Id}", [new("name", "Better job"), new("month", "5")]);
        TriggerDto after = (await july.ListAsync()).Single();

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        after.ShouldSatisfyAllConditions(t => t.Name.ShouldBe("Better job"), t => t.ExpectedMonth.ShouldBe(5));
    }

    [Test]
    [Arguments("", "9", "name", "A trigger needs a name")]
    [Arguments("New school", "3", "month", "current month or a later one")]
    [Arguments("New school", "13", "month", "Choose the month")]
    [Arguments("New school", "", "month", "Choose the month")]
    public async Task TheEditFormRefusesABadNameOrMonthAndChangesNothing(string name, string month, string field, string message)
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("Old name", 8);

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Put, $"/budgets/{setup.Year}/triggers/{trigger.Id}", [new("name", name), new("month", month)]);
        IHtmlDocument form = await response.DocumentAsync();
        TriggerDto after = (await setup.ListAsync()).Single();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.ByTestId("budget-trigger-editing").ShouldNotBeNull();
        form.QuerySelector($"[name='{field}']")!.ClosestFieldError().ShouldContain(message);
        ((IHtmlInputElement)form.ByTestId("budget-trigger-edit-name")).Value.ShouldBe(name);
        after.ShouldSatisfyAllConditions(t => t.Name.ShouldBe("Old name"), t => t.ExpectedMonth.ShouldBe(8));
    }

    [Test]
    public async Task AMemberMarksATriggerAsHappenedWithoutMovingIt()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New job", 9);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/triggers/{trigger.Id}/realize");
        TriggerDto after = (await setup.ListAsync()).Single();
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("New job has happened.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        after.ShouldSatisfyAllConditions(t => t.State.ShouldBe(TriggerState.Realized), t => t.ExpectedMonth.ShouldBe(9));
    }

    [Test]
    public async Task AMemberPutsATriggerThatHappenedBackWithoutMovingIt()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New job", 9);
        (await setup.Client.PostAsync($"/api/budgets/{setup.Year}/triggers/{trigger.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/triggers/{trigger.Id}/not-happened");
        TriggerDto after = (await setup.ListAsync()).Single();
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("New job is expected again.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        after.ShouldSatisfyAllConditions(
            t => t.State.ShouldBe(TriggerState.Expected),
            t => t.Name.ShouldBe("New job"),
            t => t.ExpectedMonth.ShouldBe(9));
    }

    [Test]
    public async Task PuttingBackATriggerThatIsExpectedChangesNothingAndStillSucceeds()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New job", 9);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/triggers/{trigger.Id}/not-happened");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("New job is expected again.");
        (await setup.ListAsync()).Single().State.ShouldBe(TriggerState.Expected);
    }

    [Test]
    public async Task ATriggerOfAnEarlierYearCannotBePutBack()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New job", 9);
        (await setup.Client.PostAsync($"/api/budgets/{setup.Year}/triggers/{trigger.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();
        await using Setup later = await setup.AtAsync(2, yearsLater: 1);

        HttpResponseMessage response = await later.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{later.Year}/triggers/{trigger.Id}/not-happened");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()
            .ShouldBe("That year is closed, so its triggers stay as they are.");
        (await later.ListAsync()).Single().State.ShouldBe(TriggerState.Realized);
    }

    [Test]
    [Arguments("Expected")]
    [Arguments("Overdue")]
    [Arguments("Happened")]
    public async Task AMemberRemovesATriggerInAnyStateAndNoAmountChanges(string state)
    {
        await using Setup setup = await SetupAsync();
        await setup.AddLineAsync("Salary");
        TriggerDto trigger = await setup.AddAsync("New job", 8);
        if (state == "Happened")
        {
            (await setup.Client.PostAsync($"/api/budgets/{setup.Year}/triggers/{trigger.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();
        }

        await using Setup now = await setup.AtAsync(state == "Overdue" ? 10 : 7);
        string before = await now.PlannedAsync();
        IElement row = (await now.PageAsync()).ByTestId("budget-trigger");
        IElement remove = row.ByTestId("budget-trigger-remove");

        HttpResponseMessage response = await now.Client.HtmxAsync(HttpMethod.Delete, remove.GetAttribute("hx-delete")!);

        row.ByTestId("budget-trigger-state").TextContent.Trim().ShouldBe(state);
        remove.GetAttribute("aria-label").ShouldBe("Remove New job");
        remove.GetAttribute("hx-confirm").ShouldBe("Remove New job? This can't be undone.");
        Toast(response).ShouldBe(("success", "Removed New job."));
        response.Triggers().ShouldContain("budget-changed");
        (await now.ListAsync()).ShouldBeEmpty();
        (await now.PlannedAsync()).ShouldBe(before);
    }

    [Test]
    public async Task ATriggerStillUsedIsNotRemovedAndTheToastNamesWhatUsesIt()
    {
        await using Setup setup = await SetupAsync();
        Guid salary = await setup.AddLineAsync("Salary");
        TriggerDto followed = await setup.AddAsync("New job", 9);
        TriggerDto proposed = await setup.AddAsync("New school", 9);
        await setup.PostAsync($"lines/{salary}/conditional-changes", new ConditionalChangeRequest(followed.Id, 10m, null));
        await setup.ProposeMoveAsync("Move in June", proposed.Id);
        string before = await setup.PlanAsync();

        HttpResponseMessage line = await setup.RemoveAsync(followed.Id);
        HttpResponseMessage proposal = await setup.RemoveAsync(proposed.Id);

        Toast(line).ShouldBe(("error", "New job can't be removed yet: changes on Salary follow it. Remove those first."));
        Toast(proposal).ShouldBe(("error", "New school can't be removed yet: the proposal Move in June uses it. Remove those first."));
        line.Triggers().ShouldNotContain("budget-changed");
        (await setup.PlanAsync()).ShouldBe(before);
        (await setup.ListAsync()).Count.ShouldBe(2);
    }

    [Test]
    public async Task ATriggerIsNotRemovedWhileAProposalIsWorkedOn()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto trigger = await setup.AddAsync("New job", 9);
        TriggerDto moved = await setup.AddAsync("New school", 9);
        Guid proposal = await setup.ProposeMoveAsync("Move in June", moved.Id);
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{proposal}/work")).EnsureSuccessStatusCode();
        string before = await setup.PlanAsync();
        string proposals = await setup.ProposalsAsync();

        HttpResponseMessage refused = await setup.RemoveAsync(trigger.Id);
        string after = await setup.PlanAsync();
        string proposalsAfter = await setup.ProposalsAsync();
        (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/proposals/{proposal}", Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage lost = await setup.RemoveAsync(trigger.Id);

        Toast(refused).ShouldBe(
            ("error", "Removing a trigger can't go into a proposal. Stop working on Move in June to remove it from the plan."));
        after.ShouldBe(before);
        proposalsAfter.ShouldBe(proposals);
        lost.Triggers().ShouldContain("nothing was saved");
        (await setup.ListAsync()).Count.ShouldBe(2);
    }

    [Test]
    public async Task ATriggerNewInAProposalHasNoRemoveButton()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("New job", 8);
        Guid proposal = (await setup.PostAsync<ProposalDto>("proposals", new CreateProposalRequest("Move in June"))).Id;
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{proposal}/work")).EnsureSuccessStatusCode();
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/triggers", [new("name", "New school"), new("month", "9")])).EnsureSuccessStatusCode();

        IElement[] rows = [.. (await setup.PageAsync()).ByTestId("budget-triggers-list").QuerySelectorAll("[data-testid='budget-trigger']")];

        rows.Select(row => (row.ByTestId("budget-trigger-name").TextContent.Trim(), row.FindByTestId("budget-trigger-remove") is not null))
            .ShouldBe([("New job", true), ("New school", false)]);
    }

    [Test]
    public async Task ATriggerThatHasGoneCannotBeEditedMovedMarkedOrRemoved()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year}/triggers/{Guid.NewGuid()}";

        HttpResponseMessage edit = await setup.Client.HtmxAsync(HttpMethod.Get, $"{url}/edit");
        HttpResponseMessage row = await setup.Client.HtmxAsync(HttpMethod.Get, url);
        HttpResponseMessage update = await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", "Gone"), new("month", "9")]);
        HttpResponseMessage realize = await setup.Client.HtmxAsync(HttpMethod.Post, $"{url}/realize");
        HttpResponseMessage notHappened = await setup.Client.HtmxAsync(HttpMethod.Post, $"{url}/not-happened");

        HttpResponseMessage remove = await setup.Client.HtmxAsync(HttpMethod.Delete, url);

        foreach (HttpResponseMessage response in new[] { edit, row, update, realize, notHappened, remove })
        {
            using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("The budget has no such trigger.");
            triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }

        (await setup.ListAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheTriggerPagesAnswerNotFoundWhileTheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        string url = $"/budgets/{TestYears.Next()}/triggers";
        Guid id = Guid.NewGuid();

        HttpResponseMessage[] responses =
        [
            await client.HtmxAsync(HttpMethod.Post, url, [new("name", "New job"), new("month", "9")]),
            await client.HtmxAsync(HttpMethod.Get, $"{url}/{id}"),
            await client.HtmxAsync(HttpMethod.Get, $"{url}/{id}/edit"),
            await client.HtmxAsync(HttpMethod.Put, $"{url}/{id}", [new("name", "Job"), new("month", "9")]),
            await client.HtmxAsync(HttpMethod.Delete, $"{url}/{id}"),
            await client.HtmxAsync(HttpMethod.Post, $"{url}/{id}/realize"),
            await client.HtmxAsync(HttpMethod.Post, $"{url}/{id}/not-happened")
        ];

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    // The tone and message of a response's toast
    private static (string? Tone, string? Message) Toast(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        JsonElement toast = triggers.RootElement.GetProperty("mnl:toast");
        return (toast.TryGetProperty("tone", out JsonElement tone) ? tone.GetString() : null, toast.GetProperty("message").GetString());
    }

    // A new year's budget, with the clock on the 15th of a month of that year
    private async Task<Setup> SetupAsync(int month = 7)
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, At(year, month));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();

        return new Setup(factory, client, year, fixture);
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year, PostgresApiFixture fixture)
        : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public async Task<TriggerDto> AddAsync(string name, int month)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/triggers", new AddTriggerRequest(name, month), Cancellation);
            response.EnsureSuccessStatusCode();

            return (await response.Content.ReadFromJsonAsync<TriggerDto>(Cancellation))!;
        }

        public async Task<IReadOnlyList<TriggerDto>> ListAsync() =>
            (await client.GetFromJsonAsync<IReadOnlyList<TriggerDto>>($"/api/budgets/{year}/triggers", Cancellation))!;

        public Task<HttpResponseMessage> RemoveAsync(Guid triggerId) =>
            client.HtmxAsync(HttpMethod.Delete, $"/budgets/{year}/triggers/{triggerId}");

        public async Task<IHtmlDocument> PageAsync() =>
            await (await client.GetAsync($"/budgets?year={year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        public Task<string> PlanAsync() => client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);

        public Task<string> ProposalsAsync() => client.GetStringAsync($"/api/budgets/{year}/proposals", Cancellation);

        // What the plan's categories and lines hold, without its triggers
        public async Task<string> PlannedAsync()
        {
            using JsonDocument plan = JsonDocument.Parse(await PlanAsync());
            return plan.RootElement.GetProperty("categories").GetRawText();
        }

        // An income line that plans R20 000 a month, in a category of its own
        public async Task<Guid> AddLineAsync(string name)
        {
            User member = await UserApiTestData.ProvisionUserAsync(
                factory.Services, externalId: $"external-{Guid.NewGuid():N}", email: $"member-{Guid.NewGuid():N}@menlo.app", displayName: "Trigger Member");
            CategoryDto category = await PostAsync<CategoryDto>("categories", new AddCategoryRequest($"{name} category"));
            LineDto line = await PostAsync<LineDto>(
                "lines",
                new AddLineRequest(category.Id, name, LineDirection.Income, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)));
            await PostAsync("commits", new CommitRequest(7, [new LineAmountDto(line.Id, 20_000m)]));
            return line.Id;
        }

        // A proposal that moves a trigger to October
        public async Task<Guid> ProposeMoveAsync(string name, Guid triggerId)
        {
            ProposalDto proposal = await PostAsync<ProposalDto>("proposals", new CreateProposalRequest(name));
            await PostAsync($"proposals/{proposal.Id}/changes", new StageProposalChangeRequest(ProposalChangeKind.TriggerChange, Month: 10, TriggerId: triggerId));
            return proposal.Id;
        }

        public async Task PostAsync(string path, object body) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/{path}", body, Cancellation)).EnsureSuccessStatusCode();

        public async Task<T> PostAsync<T>(string path, object body)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/{path}", body, Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<T>(Cancellation))!;
        }

        // Another app over the same database, with the clock at a different time
        public async Task<Setup> AtAsync(int month, int yearsLater = 0)
        {
            PostgresTestWebApplicationFactory other = fixture.CreateFactory(BudgetOn, At(year + yearsLater, month));
            HttpClient otherClient = await other.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);

            return new Setup(other, otherClient, year, fixture);
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

internal static class TriggerPageHtml
{
    // The message under the field a control belongs to: the error text of its MnlFormField
    public static string ClosestFieldError(this IElement control)
    {
        IElement? field = control.Closest(".mnl-form-field");

        return field?.QuerySelector(".mnl-form-field__error")?.TextContent ?? string.Empty;
    }
}

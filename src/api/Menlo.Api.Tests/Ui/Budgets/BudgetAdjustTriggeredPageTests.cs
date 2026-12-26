using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The Adjust panel's "Who pays once something happens" and "Rental share once something happens" forms, in the plan and
/// while working on a proposal, against a real PostgreSQL database. The current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetAdjustTriggeredPageTests(PostgresApiFixture fixture) : TestFixture
{
    private const string Payers = "triggered-payers";
    private const string RentalShare = "triggered-rental-share";

    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    // ---- The panel ----

    [Test]
    [Arguments(LineType.Fixed)]
    [Arguments(LineType.Event)]
    public async Task AnExpenseLineOffersBothActionsAfterTheirDatedOnes(LineType type)
    {
        await using Setup setup = await SetupAsync(type);

        IHtmlDocument panel = await setup.GetAsync(setup.Url(string.Empty).TrimEnd('/'));

        string[] keys = [.. panel.QuerySelectorAll("[data-testid^='adjust-action-']").Select(e => e.GetAttribute("data-testid")!["adjust-action-".Length..])];
        keys[^4..].ShouldBe(["payers", Payers, "rental-share", RentalShare]);
        panel.ByTestId($"adjust-action-{Payers}").TextContent.Trim().ShouldBe("Who pays once something happens");
        panel.ByTestId($"adjust-action-{Payers}").GetAttribute("hx-get").ShouldBe(setup.Url(Payers));
        panel.ByTestId($"adjust-action-{RentalShare}").TextContent.Trim().ShouldBe("Rental share once something happens");
        panel.ByTestId($"adjust-action-{RentalShare}").GetAttribute("hx-get").ShouldBe(setup.Url(RentalShare));
    }

    // ---- Who pays ----

    [Test]
    public async Task ThePayersFormOffersTheTriggersAndStartsFromTheSplitInEffect()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument form = await setup.GetAsync(setup.Url(Payers));

        form.ByTestId("budget-adjust-triggered-payers-form").GetAttribute("hx-post").ShouldBe(setup.Url(Payers));
        ((IHtmlSelectElement)form.ByTestId("adjust-triggered-payers-trigger")).Options.Select(o => o.Text)
            .ShouldBe([$"New job, September {setup.Year}", "A new trigger"]);
        ((IHtmlSelectElement)form.ByTestId("adjust-payer")).Value.ShouldBe(setup.Sam.ToString());
        ((IHtmlInputElement)form.ByTestId("adjust-payer-percent")).Value.ShouldBe("100");
        form.ByTestId("adjust-payers-total").TextContent.Trim().ShouldBe("100%");
        form.FindByTestId("adjust-triggered-payers-changes").ShouldBeNull();
        form.ByTestId("adjust-save").ShouldNotBeNull();
    }

    [Test]
    public async Task AMemberChangesWhoPaysFromATriggerThenRemovesIt()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage saved = await setup.PostAsync(Payers, setup.PayersForm(setup.Trigger.ToString(), 60, 40));
        TriggeredPayersDto change = (await setup.LineAsync()).TriggeredPayers!.Single();
        IHtmlDocument listed = await setup.GetAsync(setup.Url(Payers));
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{setup.Url(Payers)}/{change.Id}");

        ItShouldHaveSaved(saved, "Saved who pays for Rates once New job happens.");
        change.TriggerId.ShouldBe(setup.Trigger);
        change.Payers.Select(p => (p.UserId, p.Percent)).ShouldBe([(setup.Sam, 60), (setup.Alex, 40)], ignoreOrder: true);
        IElement item = listed.ByTestId("adjust-triggered-payers-change");
        item.ByTestId("adjust-triggered-payers-change-rate").TextContent.ShouldBe("Sam 60%, Alex 40%");
        item.ByTestId("adjust-triggered-payers-change-trigger").TextContent.ShouldBe($"once New job happens, expected September {setup.Year}");
        IElement remove = item.ByTestId("adjust-triggered-payers-change-remove");
        remove.GetAttribute("hx-delete").ShouldBe($"{setup.Url(Payers)}/{change.Id}");
        remove.GetAttribute("aria-label").ShouldBe("Remove Sam 60%, Alex 40% once New job happens");
        item.FindByTestId("adjust-in-proposal").ShouldBeNull();
        ItShouldHaveSaved(removed, "Removed the who-pays change on Rates that follows a trigger.");
        ((await setup.LineAsync()).TriggeredPayers ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task ANewTriggerAndWhoPaysFromItAreOneSave()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage saved = await setup.PostAsync(Payers, setup.PayersForm("new", 50, 50, "  New school ", "10"));

        ItShouldHaveSaved(saved, "Saved who pays for Rates once New school happens.");
        TriggerDto made = (await setup.TriggersAsync()).Single(t => t.Name == "New school");
        made.ExpectedMonth.ShouldBe(10);
        (await setup.LineAsync()).TriggeredPayers!.Single().TriggerId.ShouldBe(made.Id);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RefusedPayersLeaveNoTriggerAndKeepWhatWasTyped(bool working)
    {
        await using Setup setup = await SetupAsync();
        if (working)
        {
            await setup.WorkAsync();
        }

        // The shares add up, so only the change itself is refused, after the trigger was made
        HttpResponseMessage refused = await setup.PostAsync(
            Payers,
            [new("trigger", "new"), new("newName", "New school"), new("newMonth", "10"), new("payerId", Guid.NewGuid().ToString()), new("payerPercent", "100")]);
        IHtmlDocument form = await refused.DocumentAsync();

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-payer").TextContent.ShouldNotBeNullOrWhiteSpace();
        ((IHtmlSelectElement)form.ByTestId("adjust-triggered-payers-trigger")).Value.ShouldBe("new");
        ((IHtmlSelectElement)form.ByTestId("adjust-triggered-payers-trigger")).Options.Length.ShouldBe(2); // the refused one isn't on offer
        ((IHtmlInputElement)form.ByTestId("adjust-triggered-payers-new-name")).Value.ShouldBe("New school");
        ((IHtmlSelectElement)form.ByTestId("adjust-triggered-payers-new-month")).Value.ShouldBe("10");
        await ItShouldHaveKeptNothingAsync(setup);
    }

    [Test]
    public async Task SharesThatDoNotAddUpAndATriggerWithoutANameAreRefusedOnTheirFields()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage refused = await setup.PostAsync(Payers, setup.PayersForm("new", 60, 30, newName: " ", newMonth: "soon"));
        IHtmlDocument form = await refused.DocumentAsync();

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-triggered-payers-new-name").TextContent.ShouldContain("Name the trigger");
        form.ByTestId("error-adjust-triggered-payers-new-month").TextContent.ShouldContain("Choose the month");
        form.ByTestId("error-adjust-payer").TextContent.ShouldNotBeNullOrWhiteSpace();
        form.ByTestId("adjust-payers-total").TextContent.Trim().ShouldBe("90%");
        await ItShouldHaveKeptNothingAsync(setup);
    }

    // ---- The rental share ----

    [Test]
    public async Task AMemberSharesTheLineWithAUnitFromATriggerThenRemovesIt()
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, string name) = await setup.AddUnitAsync();

        IHtmlDocument empty = await setup.GetAsync(setup.Url(RentalShare));
        HttpResponseMessage saved = await setup.PostAsync(RentalShare, ShareForm(setup.Trigger.ToString(), unit.ToString(), "32.5"));
        TriggeredRentalShareDto share = (await setup.LineAsync()).TriggeredRentalShares!.Single();
        IHtmlDocument listed = await setup.GetAsync(setup.Url(RentalShare));
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{setup.Url(RentalShare)}/{share.Id}");

        empty.ByTestId("budget-adjust-triggered-rental-share-form").GetAttribute("hx-post").ShouldBe(setup.Url(RentalShare));
        ((IHtmlSelectElement)empty.ByTestId("adjust-triggered-rental-unit")).Options.Select(o => (o.Value, o.Text)).ShouldContain((unit.ToString(), name));
        ((IHtmlInputElement)empty.ByTestId("adjust-triggered-rental-percent")).Value.ShouldBeEmpty();
        ItShouldHaveSaved(saved, "Saved the rental share of Rates once New job happens.");
        (share.TriggerId, share.RentalUnitId, share.Percent).ShouldBe((setup.Trigger, unit, 32.5m));
        IElement item = listed.ByTestId("adjust-triggered-rental-change");
        item.ByTestId("adjust-triggered-rental-change-rate").TextContent.ShouldBe($"32.5% to {name}");
        item.ByTestId("adjust-triggered-rental-change-trigger").TextContent.ShouldBe($"once New job happens, expected September {setup.Year}");
        item.ByTestId("adjust-triggered-rental-change-remove").GetAttribute("aria-label").ShouldBe($"Remove 32.5% to {name} once New job happens");
        ItShouldHaveSaved(removed, "Removed the rental share of Rates that follows a trigger.");
        ((await setup.LineAsync()).TriggeredRentalShares ?? []).ShouldBeEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ARefusedShareLeavesNoTriggerAndKeepsWhatWasTyped(bool working)
    {
        await using Setup setup = await SetupAsync();
        await setup.AddUnitAsync();
        if (working)
        {
            await setup.WorkAsync();
        }

        HttpResponseMessage refused = await setup.PostAsync(RentalShare, ShareForm("new", Guid.NewGuid().ToString(), "30", "New school", "10"));
        IHtmlDocument form = await refused.DocumentAsync();

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-triggered-rental-unit").TextContent.ShouldNotBeNullOrWhiteSpace();
        ((IHtmlInputElement)form.ByTestId("adjust-triggered-rental-percent")).Value.ShouldBe("30");
        ((IHtmlInputElement)form.ByTestId("adjust-triggered-rental-new-name")).Value.ShouldBe("New school");
        await ItShouldHaveKeptNothingAsync(setup);
    }

    [Test]
    public async Task ABadTriggerUnitAndPercentageAreRefusedOnTheirFields()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddUnitAsync();

        HttpResponseMessage refused = await setup.PostAsync(RentalShare, ShareForm(Guid.NewGuid().ToString(), "a flat", "120"));
        IHtmlDocument form = await refused.DocumentAsync();

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("error-adjust-triggered-rental-trigger").TextContent.ShouldContain("Choose what has to happen");
        form.ByTestId("error-adjust-triggered-rental-unit").TextContent.ShouldContain("Choose the rental unit.");
        form.ByTestId("error-adjust-triggered-rental-percent").TextContent.ShouldContain("Enter a percentage from 0 to 100");
        await ItShouldHaveKeptNothingAsync(setup);
    }

    // ---- While working on a proposal ----

    [Test]
    [Arguments(Payers, false)]
    [Arguments(Payers, true)]
    [Arguments(RentalShare, false)]
    [Arguments(RentalShare, true)]
    public async Task ASaveWhileWorkingIsStagedAndTakenOutAgain(string kind, bool newTrigger)
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, string name) = await setup.AddUnitAsync();
        await setup.WorkAsync();
        PlanDto before = await setup.PlanAsync();
        string trigger = newTrigger ? "new" : setup.Trigger.ToString();
        string happens = newTrigger ? "New school" : "New job";
        (string prefix, string text, string toast, ProposalChangeKind expected, KeyValuePair<string, string>[] fields) = kind == Payers
            ? ("adjust-triggered-payers", "Sam 60%, Alex 40%", $"Staged who pays for Rates once {happens} happens into Later.", ProposalChangeKind.TriggeredPayers, setup.PayersForm(trigger, 60, 40, "New school", "10"))
            : ("adjust-triggered-rental", $"30% to {name}", $"Staged the rental share of Rates once {happens} happens into Later.", ProposalChangeKind.TriggeredRentalShare, ShareForm(trigger, unit.ToString(), "30", "New school", "10"));

        HttpResponseMessage staged = await setup.PostAsync(kind, fields);
        IReadOnlyList<ProposalChangeDto> changes = await setup.ChangesAsync();
        IHtmlDocument listed = await setup.GetAsync(setup.Url(kind));
        IElement item = listed.ByTestId($"{prefix}-change");
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, item.ByTestId($"{prefix}-change-remove").GetAttribute("hx-delete")!);

        ItShouldHaveSaved(staged, toast);
        changes.Select(c => c.Kind).ShouldBe(newTrigger ? [ProposalChangeKind.NewTrigger, expected] : [expected]);
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        item.ByTestId($"{prefix}-change-rate").TextContent.ShouldBe(text);
        item.ByTestId($"{prefix}-change-trigger").TextContent.ShouldContain($"once {happens} happens");
        item.ByTestId("adjust-in-proposal").TextContent.ShouldBe("In the proposal");
        item.ByTestId($"{prefix}-change-remove").GetAttribute("aria-label")!.ShouldEndWith("out of the proposal");
        Toast(removed).ShouldEndWith("out of Later.");
        (await setup.ChangesAsync()).ShouldNotContain(c => c.Kind == expected);
    }

    [Test]
    [Arguments(Payers, "the who-pays change on Rates that follows a trigger")]
    [Arguments(RentalShare, "the rental share of Rates that follows a trigger")]
    public async Task RemovingThePlansOwnWhileWorkingStagesTheRemovalAndThePlanKeepsIt(string kind, string what)
    {
        await using Setup setup = await SetupAsync();
        (Guid unit, _) = await setup.AddUnitAsync();
        ItShouldHaveSaved(await setup.PostAsync(kind, kind == Payers ? setup.PayersForm(setup.Trigger.ToString(), 60, 40) : ShareForm(setup.Trigger.ToString(), unit.ToString(), "30")));
        PlanLineDto line = await setup.LineAsync();
        Guid effect = kind == Payers ? line.TriggeredPayers!.Single().Id : line.TriggeredRentalShares!.Single().Id;
        await setup.WorkAsync();
        PlanDto before = await setup.PlanAsync();

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Delete, $"{setup.Url(kind)}/{effect}");

        Toast(removed).ShouldStartWith($"Staged removing {what}");
        (await setup.ChangesAsync()).ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.Removal);
        JsonSerializer.Serialize(await setup.PlanAsync()).ShouldBe(JsonSerializer.Serialize(before));
        (await setup.GetAsync(setup.Url(kind))).QuerySelectorAll("[hx-delete]").ShouldBeEmpty();
    }

    // ---- What can't be saved ----

    [Test]
    [Arguments(Payers)]
    [Arguments(RentalShare)]
    public async Task AFrozenYearShowsWhyThereIsNothingToSave(string kind)
    {
        await using Setup setup = await SetupAsync(currentYearOffset: 1);
        await setup.AddUnitAsync();

        IHtmlDocument form = await setup.GetAsync(setup.Url(kind));

        form.ByTestId("budget-adjust-form-message").TextContent.ShouldContain("frozen");
        form.FindByTestId("adjust-save").ShouldBeNull();
    }

    [Test]
    [Arguments(Payers)]
    [Arguments(RentalShare)]
    public async Task AMissingLineOrChangeSaysSo(string kind)
    {
        await using Setup setup = await SetupAsync();
        string gone = $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/adjust/{kind}";
        KeyValuePair<string, string>[] fields = [new("trigger", "new"), new("newName", "New school"), new("newMonth", "10")];

        HttpResponseMessage[] answers =
        [
            await setup.Client.HtmxAsync(HttpMethod.Get, gone),
            await setup.Client.HtmxAsync(HttpMethod.Post, gone, fields),
            await setup.Client.HtmxAsync(HttpMethod.Delete, $"{gone}/{Guid.NewGuid()}"),
            await setup.Client.HtmxAsync(HttpMethod.Delete, $"{setup.Url(kind)}/{Guid.NewGuid()}")
        ];

        answers.ShouldAllBe(a => a.StatusCode == HttpStatusCode.NoContent);
        answers.Select(a => JsonDocument.Parse(a.Triggers()).RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString()).ShouldAllBe(t => t == "error");
        await ItShouldHaveKeptNothingAsync(setup);
    }

    private static KeyValuePair<string, string>[] ShareForm(string trigger, string unit, string percent, string newName = "", string newMonth = "9") =>
        [new("trigger", trigger), new("newName", newName), new("newMonth", newMonth), new("rentalUnitId", unit), new("percent", percent)];

    private static string Toast(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        return triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!;
    }

    private static void ItShouldHaveSaved(HttpResponseMessage response, string? toast = null)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        if (toast is not null)
        {
            Toast(response).ShouldBe(toast);
        }
    }

    private static async Task ItShouldHaveKeptNothingAsync(Setup setup)
    {
        PlanLineDto line = await setup.LineAsync();
        (line.TriggeredPayers ?? []).ShouldBeEmpty();
        (line.TriggeredRentalShares ?? []).ShouldBeEmpty();
        (await setup.TriggersAsync()).ShouldHaveSingleItem().Name.ShouldBe("New job");
        (await setup.ChangesAsync()).ShouldBeEmpty();
    }

    // A year with Rates, paid by Sam, a trigger expected in September, and an open proposal
    private async Task<Setup> SetupAsync(LineType lineType = LineType.Fixed, int currentYearOffset = 0)
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory open = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await open.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        Guid sam = await MemberAsync(open, "Sam");
        Guid alex = await MemberAsync(open, "Alex");
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        Guid home = (await SendAsync<CategoryDto>(client, $"/api/budgets/{year}/categories", new AddCategoryRequest("Home", null))).Id;
        Guid rates = (await SendAsync<LineDto>(
            client,
            $"/api/budgets/{year}/lines",
            new AddLineRequest(home, "Rates", LineDirection.Expense, lineType, [new PayerDto(sam, 100)], new BeneficiaryDto(Household: true)))).Id;
        Guid trigger = (await SendAsync<TriggerDto>(client, $"/api/budgets/{year}/triggers", new AddTriggerRequest("New job", 9))).Id;
        Guid proposal = (await SendAsync<ProposalDto>(client, $"/api/budgets/{year}/proposals", new CreateProposalRequest("Later"))).Id;
        if (currentYearOffset == 0)
        {
            return new Setup(open, client, year, rates, trigger, proposal, sam, alex);
        }

        // The same year, seen from a later one
        client.Dispose();
        await open.DisposeAsync();
        PostgresTestWebApplicationFactory later = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year + currentYearOffset, 7, 15, 10, 0, 0, TimeSpan.Zero));

        return new Setup(later, await later.CreateAntiforgeryClientAsync(NoRedirects, Cancellation), year, rates, trigger, proposal, sam, alex);
    }

    private static async Task<Guid> MemberAsync(PostgresTestWebApplicationFactory factory, string name) =>
        (await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: name)).Id.Value;

    private static async Task<T> SendAsync<T>(HttpClient client, string url, object request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(url, request, Json, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Json, Cancellation))!;
    }

    private sealed class Setup(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year,
        Guid line,
        Guid trigger,
        Guid proposal,
        Guid sam,
        Guid alex) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public Guid Trigger => trigger;

        public Guid Sam => sam;

        public Guid Alex => alex;

        public string Url(string kind) => $"/budgets/{year}/lines/{line}/adjust/{kind}";

        public KeyValuePair<string, string>[] PayersForm(string trigger, int samPays, int alexPays, string newName = "", string newMonth = "9") =>
        [
            new("trigger", trigger), new("newName", newName), new("newMonth", newMonth),
            new("payerId", sam.ToString()), new("payerPercent", samPays.ToString()),
            new("payerId", alex.ToString()), new("payerPercent", alexPays.ToString())
        ];

        public async Task<IHtmlDocument> GetAsync(string url) => await (await client.HtmxAsync(HttpMethod.Get, url)).DocumentAsync();

        public Task<HttpResponseMessage> PostAsync(string kind, KeyValuePair<string, string>[] fields) => client.HtmxAsync(HttpMethod.Post, Url(kind), fields);

        public async Task WorkAsync() =>
            (await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/proposals/{proposal}/work")).IsSuccessStatusCode.ShouldBeTrue();

        public async Task<(Guid Id, string Name)> AddUnitAsync()
        {
            string name = $"Unit {Guid.NewGuid():N}";
            return ((await SendAsync<RentalUnitDto>(client, "/api/rental-units", new CreateRentalUnitRequest(name))).Id, name);
        }

        // The stored plan, never previewed
        public async Task<PlanDto> PlanAsync() =>
            (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Json, Cancellation))!;

        public async Task<PlanLineDto> LineAsync() => (await PlanAsync()).Categories.Single().Lines.Single();

        public async Task<IReadOnlyList<TriggerDto>> TriggersAsync() =>
            (await client.GetFromJsonAsync<IReadOnlyList<TriggerDto>>($"/api/budgets/{year}/triggers", Json, Cancellation))!;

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

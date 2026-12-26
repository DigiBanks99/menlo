using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// Adding, renaming and removing payslips in the Year tools, against a real PostgreSQL database. Unless a test says
/// otherwise, it is January of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPayslipToolsPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ABudgetWithNoPayslipsOffersToAddTheFirst()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.YearToolsAsync();

        ItShouldSayThereAreNone();
        ItShouldStartWithTheMemberUsingThePage();
        ItShouldOfferThePayslipsCategoryThenTheLowestLevelOnes();

        void ItShouldSayThereAreNone() => page.ByTestId("payslip-tools-empty").TextContent.Trim().ShouldBe("No payslips yet.");

        void ItShouldStartWithTheMemberUsingThePage()
        {
            IHtmlSelectElement owner = (IHtmlSelectElement)page.ByTestId("payslip-tools-owner-input");
            owner.SelectedOptions.Single().TextContent.Trim().ShouldBe(TestAuthHandler.DefaultName);
            owner.Options.ShouldContain(option => option.Value == setup.Member.ToString());
        }

        void ItShouldOfferThePayslipsCategoryThenTheLowestLevelOnes() =>
            ((IHtmlSelectElement)page.ByTestId("payslip-tools-category-input")).Options.Select(option => option.TextContent.Trim())
                .ShouldBe(["In a Payslips category", "Home › Water"]);
    }

    [Test]
    public async Task AnAddedPayslipIsListedWithItsNetPayLineAndOfferedByTheLineForm()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.AddAsync(" Main job ");
        PayslipDto payslip = (await setup.PayslipsAsync()).ShouldHaveSingleItem().Payslip;
        IHtmlDocument page = await setup.YearToolsAsync();
        IHtmlDocument lineForm = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/categories/{payslip.NetPay.CategoryId}/lines/new")).DocumentAsync();

        ItShouldSaySo();
        ItShouldListItWithItsOwner();
        await ItShouldPutTheNetPayInThePayslipsCategoryAsync();
        ItShouldBeOfferedByTheLineForm();

        void ItShouldSaySo()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            response.Triggers().ShouldContain("Added Main job.");
            response.Triggers().ShouldContain("budget-changed");
        }

        void ItShouldListItWithItsOwner()
        {
            page.ByTestId("payslip-tools-name").TextContent.ShouldBe("Main job");
            page.ByTestId("payslip-tools-owner").TextContent.Trim().ShouldBe(setup.MemberName);
            page.ByTestId("payslip-tools-remove").GetAttribute("hx-confirm").ShouldBe("Remove Main job? Its net pay line goes too.");
            ((IHtmlSelectElement)page.ByTestId("payslip-tools-category-input")).Options[0].TextContent.Trim().ShouldBe("With the other payslips");
        }

        async Task ItShouldPutTheNetPayInThePayslipsCategoryAsync() =>
            (await setup.CategoryNameAsync(payslip.NetPay.CategoryId)).ShouldBe("Payslips");

        void ItShouldBeOfferedByTheLineForm() =>
            ((IHtmlSelectElement)lineForm.ByTestId("line-payslip")).Options.ShouldContain(option => option.Value == payslip.Id.ToString());
    }

    [Test]
    public async Task ANetPayGoesInTheChosenCategoryOrWithTheOtherPayslips()
    {
        await using Setup setup = await SetupAsync();

        (await setup.AddAsync("Main job", category: setup.Water.ToString())).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await setup.AddAsync("Side job")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await setup.PayslipsAsync()).Select(payslip => payslip.Payslip.NetPay.CategoryId).ShouldBe([setup.Water, setup.Water]);
    }

    [Test]
    public async Task ANameTheMemberAlreadyUsesIsRefusedOnTheNameButAnotherMemberCanUseIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        await setup.AddAsync("Side job");
        Guid side = (await setup.PayslipsAsync()).Single(payslip => payslip.Payslip.Name == "Side job").Payslip.Id;
        (Guid other, string _) = await setup.NewMemberAsync();

        HttpResponseMessage added = await setup.AddAsync("MAIN JOB");
        HttpResponseMessage renamed = await setup.RenameAsync(side, "main job");
        HttpResponseMessage others = await setup.AddAsync("Main job", owner: other.ToString());

        await ItShouldBeRefusedOnTheNameAsync(added, "payslip-tools-name-input", "MAIN JOB");
        await ItShouldBeRefusedOnTheNameAsync(renamed, "payslip-tools-edit-name", "main job");
        others.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Test]
    [Arguments(0)]
    [Arguments(91)]
    public async Task ABlankOrLongNameIsRefusedAndKeepsWhatWasTyped(int length)
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        Guid id = (await setup.PayslipsAsync()).Single().Payslip.Id;
        string name = new('a', length);

        IHtmlDocument form = await ItShouldBeRefusedOnTheNameAsync(
            await setup.AddAsync(name, category: setup.Water.ToString()), "payslip-tools-name-input", name);
        await ItShouldBeRefusedOnTheNameAsync(await setup.RenameAsync(id, name), "payslip-tools-edit-name", name);

        ((IHtmlSelectElement)form.ByTestId("payslip-tools-owner-input")).Value.ShouldBe(setup.Member.ToString());
        ((IHtmlSelectElement)form.ByTestId("payslip-tools-category-input")).Value.ShouldBe(setup.Water.ToString());
        (await setup.PayslipsAsync()).ShouldHaveSingleItem().Payslip.Name.ShouldBe("Main job");
    }

    [Test]
    public async Task AnOwnerOrCategoryThatCannotBeUsedIsRefusedOnItsField()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument unknownOwner = await RefusedAsync(await setup.AddAsync("Main job", owner: Guid.NewGuid().ToString()));
        IHtmlDocument noOwner = await RefusedAsync(await setup.AddAsync("Main job", owner: ""));
        IHtmlDocument goneCategory = await RefusedAsync(await setup.AddAsync("Main job", category: Guid.NewGuid().ToString()));
        IHtmlDocument parentCategory = await RefusedAsync(await setup.AddAsync("Main job", category: setup.Home.ToString()));
        IHtmlDocument notACategory = await RefusedAsync(await setup.AddAsync("Main job", category: "nowhere"));

        unknownOwner.FindByTestId("error-payslip-add-owner").ShouldNotBeNull();
        noOwner.ByTestId("error-payslip-add-owner").TextContent.Trim().ShouldBe("Choose whose payslip it is.");
        goneCategory.FindByTestId("error-payslip-add-category").ShouldNotBeNull();
        parentCategory.FindByTestId("error-payslip-add-category").ShouldNotBeNull();
        notACategory.ByTestId("error-payslip-add-category").TextContent.Trim().ShouldBe("Choose where its net pay goes.");
        (await setup.PayslipsAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task ARenameChangesTheNetPayLinesNameAndNothingElse()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        PayslipDto before = (await setup.PayslipsAsync()).Single().Payslip;
        await setup.AddSalaryAsync(before);
        before = (await setup.PayslipsAsync()).Single().Payslip;

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"{setup.Url}/{before.Id}/edit")).DocumentAsync();
        HttpResponseMessage response = await setup.RenameAsync(before.Id, "New job");
        PayslipLinesDto after = (await setup.PayslipsAsync()).Single();
        IHtmlDocument row = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"{setup.Url}/{before.Id}")).DocumentAsync();

        ((IHtmlInputElement)form.ByTestId("payslip-tools-edit-name")).Value.ShouldBe("Main job");
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Triggers().ShouldContain("Saved New job.");
        row.ByTestId("payslip-tools-name").TextContent.ShouldBe("New job");
        after.Payslip.NetPay.Name.ShouldBe("New job net pay");
        after.Payslip.NetPay.Id.ShouldBe(before.NetPay.Id);
        after.Payslip.NetPayPlan.ShouldBe(before.NetPayPlan);
        after.Lines.ShouldHaveSingleItem().Name.ShouldBe("Salary");
    }

    [Test]
    public async Task APayslipWithNoLinesIsRemovedWithItsNetPayLine()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job", category: setup.Water.ToString());
        PayslipDto payslip = (await setup.PayslipsAsync()).Single().Payslip;

        HttpResponseMessage response = await setup.RemoveAsync(payslip.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Triggers().ShouldContain("Removed Main job.");
        response.Triggers().ShouldContain("budget-changed");
        (await setup.PayslipsAsync()).ShouldBeEmpty();
        (await setup.PlanAsync()).ShouldNotContain(payslip.NetPay.Id.ToString());
    }

    [Test]
    public async Task APayslipWithLinesSaysWhyItIsNotRemoved()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        PayslipDto payslip = (await setup.PayslipsAsync()).Single().Payslip;
        await setup.AddSalaryAsync(payslip);

        await ItShouldNotBeRemovedAsync(setup, payslip, "A payslip with lines other than its net pay can't be removed.");
    }

    [Test]
    public async Task APayslipALineFollowsSaysWhyItIsNotRemoved()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        PayslipDto payslip = (await setup.PayslipsAsync()).Single().Payslip;
        LineDto tithe = await setup.PostAsync<LineDto>(
            "lines",
            new AddLineRequest(setup.Water, "Tithe", LineDirection.Expense, LineType.Fixed, [new PayerDto(setup.Member, 100)], new BeneficiaryDto(Household: true)));
        (await setup.Client.PatchAsJsonAsync(
            $"/api/budgets/{setup.Year}/lines/{tithe.Id}",
            new EditLineRequest(Percentage: new PercentageValue(10m, BasePayslipId: payslip.Id)),
            Cancellation)).EnsureSuccessStatusCode();

        await ItShouldNotBeRemovedAsync(setup, payslip, "Tithe follows Main job gross. Change or clear its percentage first.");
    }

    [Test]
    public async Task APayslipWhoseNetPayHasAPaymentSaysWhyItIsNotRemoved()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        PayslipDto payslip = (await setup.PayslipsAsync()).Single().Payslip;
        await setup.PostAsync<JsonElement>(
            "payments",
            new RecordPaymentRequest(PaymentKind.IncomePayment, new DateOnly(setup.Year, 1, 5), 120m, setup.Member, null, [new PaymentSplitRequest(payslip.NetPay.Id, null, 120m)]));

        await ItShouldNotBeRemovedAsync(setup, payslip, "Main job net pay has payments, so the payslip can't be removed.");
    }

    [Test]
    public async Task APayslipWithNetPayPlannedInAFrozenMonthSaysWhyItIsNotRemoved()
    {
        await using Setup january = await SetupAsync();
        await january.AddAsync("Main job");
        PayslipDto payslip = (await january.PayslipsAsync()).Single().Payslip;
        (await january.Client.PutAsJsonAsync(
            $"/api/budgets/{january.Year}/lines/{payslip.NetPay.Id}/overrides/1", new OverrideRequest(20_000m), Cancellation)).EnsureSuccessStatusCode();
        await using Setup may = await january.AtAsync(fixture, january.Year, 5);

        await ItShouldNotBeRemovedAsync(
            may, payslip, "Main job net pay has an amount planned in a month that is already frozen, so the payslip can't be removed.");
    }

    [Test]
    public async Task NothingIsSavedWhileAProposalIsWorkedOn()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        Guid id = (await setup.PayslipsAsync()).Single().Payslip.Id;
        await setup.WorkAsync();
        string before = await setup.PlanAsync();

        IHtmlDocument added = await RefusedAsync(await setup.AddAsync("Side job"));
        IHtmlDocument renamed = await RefusedAsync(await setup.RenameAsync(id, "Side job"));
        HttpResponseMessage removed = await setup.RemoveAsync(id);

        added.ByTestId("payslip-tools-form-error").TextContent.ShouldContain("Adding a payslip can't go into a proposal. Stop working on Move in June");
        ((IHtmlInputElement)added.ByTestId("payslip-tools-name-input")).Value.ShouldBe("Side job");
        renamed.ByTestId("payslip-tools-form-error").TextContent.ShouldContain("Renaming a payslip can't go into a proposal. Stop working on Move in June");
        Toast(removed).ShouldStartWith("Removing a payslip can't go into a proposal. Stop working on Move in June");
        (await setup.PlanAsync()).ShouldBe(before);
    }

    [Test]
    public async Task AChangeAfterTheProposalWorkedOnHasGoneIsAskedForAgain()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        Guid id = (await setup.PayslipsAsync()).Single().Payslip.Id;

        foreach (Func<Task<HttpResponseMessage>> change in new Func<Task<HttpResponseMessage>>[]
        {
            () => setup.AddAsync("Side job"),
            () => setup.RenameAsync(id, "Side job"),
            () => setup.RemoveAsync(id)
        })
        {
            Guid proposal = await setup.WorkAsync();
            (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/proposals/{proposal}", Cancellation)).EnsureSuccessStatusCode();

            HttpResponseMessage response = await change();

            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            response.Triggers().ShouldContain("nothing was saved");
        }

        (await setup.PayslipsAsync()).ShouldHaveSingleItem().Payslip.Name.ShouldBe("Main job");
    }

    [Test]
    public async Task APayslipOrYearThatHasGoneGetsAnErrorToastAndAReload()
    {
        await using Setup setup = await SetupAsync();
        string gone = $"{setup.Url}/{Guid.NewGuid()}";

        foreach (HttpResponseMessage response in new[]
        {
            await setup.Client.HtmxAsync(HttpMethod.Get, gone),
            await setup.Client.HtmxAsync(HttpMethod.Get, $"{gone}/edit"),
            await setup.Client.HtmxAsync(HttpMethod.Put, gone, [new("name", "Main job")]),
            await setup.Client.HtmxAsync(HttpMethod.Delete, gone),
            await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{TestYears.Next()}/payslips", [new("name", "Main job")])
        })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            Toast(response).ShouldNotBeEmpty();
            response.Triggers().ShouldContain("budget-changed");
        }
    }

    [Test]
    public async Task APastYearListsItsPayslipsWithNoAddForm()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Main job");
        await using Setup later = await setup.AtAsync(fixture, setup.Year + 1, 1);

        IHtmlDocument page = await later.YearToolsAsync();

        page.ByTestId("payslip-tools-name").TextContent.ShouldBe("Main job");
        page.FindByTestId("payslip-tools-add-form").ShouldBeNull();
    }

    private static async Task<IHtmlDocument> RefusedAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        return await response.DocumentAsync();
    }

    private static async Task<IHtmlDocument> ItShouldBeRefusedOnTheNameAsync(HttpResponseMessage response, string input, string typed)
    {
        IHtmlDocument form = await RefusedAsync(response);
        IHtmlInputElement name = (IHtmlInputElement)form.ByTestId(input);
        name.Value.ShouldBe(typed);
        form.ByTestId($"error-{name.Id}").TextContent.Trim().ShouldNotBeEmpty();
        return form;
    }

    private static async Task ItShouldNotBeRemovedAsync(Setup setup, PayslipDto payslip, string reason)
    {
        string before = await setup.PlanAsync();

        HttpResponseMessage response = await setup.RemoveAsync(payslip.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(response).ShouldBe(reason);
        response.Triggers().ShouldNotContain("budget-changed");
        (await setup.PlanAsync()).ShouldBe(before);
    }

    // The message of a response's error toast
    private static string Toast(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        JsonElement toast = triggers.RootElement.GetProperty("mnl:toast");
        toast.GetProperty("tone").GetString().ShouldBe("error");
        return toast.GetProperty("message").GetString()!;
    }

    // A budget with a category, Home, and its subcategory, Water
    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.NextWithTheYearAfter();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = new(factory, client, year);
        (setup.Member, setup.MemberName) = await setup.NewMemberAsync();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        setup.Home = (await setup.PostAsync<CategoryDto>("categories", new AddCategoryRequest("Home"))).Id;
        setup.Water = (await setup.PostAsync<CategoryDto>("categories", new AddCategoryRequest("Water", setup.Home))).Id;
        return setup;
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public HttpClient Client => client;

        public int Year => year;

        public Guid Member { get; set; }

        public string MemberName { get; set; } = string.Empty;

        public Guid Home { get; set; }

        public Guid Water { get; set; }

        public string Url => $"/budgets/{year}/payslips";

        /// <summary>The same budget, seen at another time.</summary>
        public async Task<Setup> AtAsync(PostgresApiFixture fixture, int thenYear, int month)
        {
            PostgresTestWebApplicationFactory then = fixture.CreateFactory(BudgetOn, new DateTimeOffset(thenYear, month, 15, 10, 0, 0, TimeSpan.Zero));
            return new Setup(then, await then.CreateAntiforgeryClientAsync(cancellationToken: Cancellation), year)
            {
                Member = Member,
                MemberName = MemberName,
                Home = Home,
                Water = Water
            };
        }

        public async Task<(Guid Id, string Name)> NewMemberAsync()
        {
            string name = $"Payslip Member {Guid.NewGuid():N}";
            User member = await UserApiTestData.ProvisionUserAsync(
                factory.Services, externalId: $"external-{Guid.NewGuid():N}", email: $"member-{Guid.NewGuid():N}@menlo.app", displayName: name);
            return (member.Id.Value, name);
        }

        public async Task<IHtmlDocument> YearToolsAsync() =>
            await (await client.GetAsync($"/budgets?year={year}&panel=year", Cancellation)).DocumentAsync();

        public Task<HttpResponseMessage> AddAsync(string name, string? owner = null, string category = "") =>
            client.HtmxAsync(HttpMethod.Post, Url, [new("name", name), new("ownerId", owner ?? Member.ToString()), new("categoryId", category)]);

        public Task<HttpResponseMessage> RenameAsync(Guid id, string name) => client.HtmxAsync(HttpMethod.Put, $"{Url}/{id}", [new("name", name)]);

        public Task<HttpResponseMessage> RemoveAsync(Guid id) => client.HtmxAsync(HttpMethod.Delete, $"{Url}/{id}");

        public async Task<IReadOnlyList<PayslipLinesDto>> PayslipsAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<PayslipHandlers>().ListAsync(year, Cancellation)).ShouldNotBeNull();
        }

        public Task<string> PlanAsync() => client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);

        public async Task<string> CategoryNameAsync(Guid id) =>
            (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Json, Cancellation)).ShouldNotBeNull()
                .Categories.Single(category => category.Id == id).Name;

        public async Task AddSalaryAsync(PayslipDto payslip)
        {
            LineDto salary = await PostAsync<LineDto>(
                "lines",
                new AddLineRequest(payslip.NetPay.CategoryId, "Salary", LineDirection.Income, LineType.Fixed, null, null, PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning));
            await PostAsync<JsonElement>("commits", new CommitRequest(1, [new LineAmountDto(salary.Id, 20_000m)]));
        }

        /// <summary>Starts work on a new proposal, and gives its id.</summary>
        public async Task<Guid> WorkAsync()
        {
            ProposalDto proposal = await PostAsync<ProposalDto>("proposals", new CreateProposalRequest("Move in June"));
            (await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/proposals/{proposal.Id}/work")).EnsureSuccessStatusCode();
            return proposal.Id;
        }

        public async Task<T> PostAsync<T>(string path, object body)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/{path}", body, Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<T>(Json, Cancellation))!;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

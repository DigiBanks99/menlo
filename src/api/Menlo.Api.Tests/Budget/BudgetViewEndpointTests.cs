using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>GET /api/budgets/{year}/views/household</c> and <c>.../views/members/{userId}</c> against a real PostgreSQL
/// database, with payments created through the persistence seam.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetViewEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ASharedLineShowsEachMemberTheirShareAndTheHouseholdTheWhole()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User anna = await NewMemberAsync(factory);
        User ben = await NewMemberAsync(factory);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        LineDto rates = await AddLineAsync(client, year, new AddLineRequest(
            home.Id,
            "Rates",
            LineDirection.Expense,
            LineType.Fixed,
            [new PayerDto(anna.Id.Value, 50), new PayerDto(ben.Id.Value, 50)],
            new BeneficiaryDto(Household: true)));
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits", new CommitRequest(1, [new LineAmountDto(rates.Id, 4_000)]), Cancellation)).EnsureSuccessStatusCode();
        await RecordAsync(factory, year, anna, rates.Id, 3, 4_000m);

        BudgetViewDto annaView = await GetAsync(client, $"/api/budgets/{year}/views/members/{anna.Id.Value}");
        BudgetViewDto benView = await GetAsync(client, $"/api/budgets/{year}/views/members/{ben.Id.Value}");
        BudgetViewDto household = await GetAsync(client, $"/api/budgets/{year}/views/household");

        ItShouldShowAnnaR4000AgainstR2000();
        ItShouldShowBenR0AgainstR2000();
        ItShouldStandTheWhatIsNotRecordedInSharedByWhoPays();
        ItShouldLeaveTheHouseholdUnchanged();
        ItShouldListEachMembersNet();

        void ItShouldShowAnnaR4000AgainstR2000() => annaView.Lines.Single().ShouldSatisfyAllConditions(
            l => l.Actual[2].ShouldBe(4_000m),
            l => l.Planned[2].ShouldBe(2_000m),
            _ => annaView.MemberId.ShouldBe(anna.Id.Value));

        void ItShouldShowBenR0AgainstR2000() => benView.Lines.Single().ShouldSatisfyAllConditions(
            l => l.Actual[2].ShouldBe(0m),
            l => l.Planned[2].ShouldBe(2_000m));

        void ItShouldStandTheWhatIsNotRecordedInSharedByWhoPays() => benView.Lines.Single().Actual[3].ShouldBe(2_000m);

        void ItShouldLeaveTheHouseholdUnchanged() => household.ShouldSatisfyAllConditions(
            v => v.MemberId.ShouldBeNull(),
            v => v.Lines.Single().Planned[2].ShouldBe(4_000m),
            v => v.Lines.Single().Actual[2].ShouldBe(4_000m),
            v => v.Totals.NetActual[2].ShouldBe(-4_000m));

        void ItShouldListEachMembersNet() => household.Members.ShouldNotBeNull().ShouldContain(m => m.MemberId == anna.Id.Value);
    }

    [Test]
    public async Task AMembersViewShowsTheirPayslipAndTheHouseholdCountsNetPayNotGross()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User anna = await NewMemberAsync(factory);
        User ben = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, anna);
        (PayslipKind Kind, decimal Amount)[] figures =
        [
            (PayslipKind.Earning, 50_000), (PayslipKind.CompanyContribution, 4_000),
            (PayslipKind.DeductionBeforeTax, 5_000), (PayslipKind.Tax, 9_000), (PayslipKind.DeductionAfterTax, 500)
        ];
        List<LineAmountDto> amounts = [];
        foreach ((PayslipKind kind, decimal amount) in figures)
        {
            LineDto line = await AddLineAsync(client, year, new AddLineRequest(
                payslip.NetPay.CategoryId,
                kind.ToString(),
                kind is PayslipKind.Earning or PayslipKind.CompanyContribution ? LineDirection.Income : LineDirection.Expense,
                LineType.Fixed,
                null,
                null,
                PayslipId: payslip.Id,
                PayslipKind: kind));
            amounts.Add(new LineAmountDto(line.Id, amount));
        }

        LineDto locum = await AddLineAsync(client, year, new AddLineRequest(
            payslip.NetPay.CategoryId,
            "Locum",
            LineDirection.Income,
            LineType.Variable,
            [new PayerDto(ben.Id.Value, 100)],
            new BeneficiaryDto(MemberId: ben.Id.Value)));
        amounts.Add(new LineAmountDto(locum.Id, 5_000));
        (await client.PostAsJsonAsync($"/api/budgets/{year}/commits", new CommitRequest(1, amounts), Cancellation)).EnsureSuccessStatusCode();

        BudgetViewDto annaView = await GetAsync(client, $"/api/budgets/{year}/views/members/{anna.Id.Value}");
        BudgetViewDto benView = await GetAsync(client, $"/api/budgets/{year}/views/members/{ben.Id.Value}");
        BudgetViewDto household = await GetAsync(client, $"/api/budgets/{year}/views/household");

        ItShouldShowTheTaxableIncomeAndNetPayOnThePayslip();
        ItShouldCountOnlyNetPayAsAnnasIncome();
        ItShouldShowBenOnlyTheirOtherIncome();
        ItShouldAddUpNetPayAndOtherIncomeInTheHousehold();

        void ItShouldShowTheTaxableIncomeAndNetPayOnThePayslip() => annaView.Payslips.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.TaxableIncome[0].ShouldBe(49_000m),
            p => p.NetPay[0].ShouldBe(35_500m),
            p => p.Lines.Count.ShouldBe(6),
            p => p.Lines.Single(l => l.IsNetPay).Kind.ShouldBeNull());

        void ItShouldCountOnlyNetPayAsAnnasIncome() => annaView.Totals.IncomePlanned[0].ShouldBe(35_500m);

        void ItShouldShowBenOnlyTheirOtherIncome() => benView.ShouldSatisfyAllConditions(
            v => v.Payslips.ShouldBeEmpty(),
            v => v.Totals.IncomePlanned[0].ShouldBe(5_000m));

        void ItShouldAddUpNetPayAndOtherIncomeInTheHousehold() => household.Totals.IncomePlanned[0].ShouldBe(40_500m);
    }

    [Test]
    public async Task AViewOfAYearWithNoBudgetOrAMemberWhoHasNotSignedInIsNotFound()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);

        HttpResponseMessage noBudget = await client.GetAsync($"/api/budgets/{TestYears.Next()}/views/household", Cancellation);
        HttpResponseMessage noBudgetMember = await client.GetAsync($"/api/budgets/{TestYears.Next()}/views/members/{Guid.NewGuid()}", Cancellation);
        HttpResponseMessage stranger = await client.GetAsync($"/api/budgets/{year}/views/members/{Guid.NewGuid()}", Cancellation);

        noBudget.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        noBudgetMember.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        stranger.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory on = fixture.CreateFactory(BudgetOn);
        using HttpClient onClient = await on.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(onClient);
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient offClient = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await offClient.GetAsync($"/api/budgets/{year}/views/household", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInReadsAView()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync("/api/budgets/2027/views/household", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task PreviewingAnUnknownProposalIsRefusedTheJsonEndpointsAnswerAsBeforeAndTheHouseholdIsTheSumOfThePreviewedMembers()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User anna = await NewMemberAsync(factory);
        User ben = await NewMemberAsync(factory);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        LineDto rates = await AddLineAsync(client, year, new AddLineRequest(
            home.Id,
            "Rates",
            LineDirection.Expense,
            LineType.Fixed,
            [new PayerDto(anna.Id.Value, 50), new PayerDto(ben.Id.Value, 50)],
            new BeneficiaryDto(Household: true)));
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits", new CommitRequest(1, [new LineAmountDto(rates.Id, 4_000)]), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage created = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest("Raise rates"), Cancellation);
        ProposalDto proposal = (await created.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/proposals/{proposal.Id}/changes",
            new StageProposalChangeRequest(ProposalChangeKind.DatedChange, rates.Id, 6, 5_000m),
            Json,
            Cancellation)).EnsureSuccessStatusCode();
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        BudgetViewHandlers handlers = scope.ServiceProvider.GetRequiredService<BudgetViewHandlers>();

        Result<BudgetViewDto, BudgetError> unknownHousehold = await handlers.GetHouseholdAsync(year, Cancellation, [Guid.NewGuid()]);
        Result<BudgetViewDto, BudgetError> unknownMember = await handlers.GetMemberAsync(year, anna.Id.Value, Cancellation, [Guid.NewGuid()]);
        BudgetViewDto json = await GetAsync(client, $"/api/budgets/{year}/views/household");
        BudgetViewDto previewedHousehold = (await handlers.GetHouseholdAsync(year, Cancellation, [proposal.Id])).Value;
        BudgetViewDto previewedAnna = (await handlers.GetMemberAsync(year, anna.Id.Value, Cancellation, [proposal.Id])).Value;
        BudgetViewDto previewedBen = (await handlers.GetMemberAsync(year, ben.Id.Value, Cancellation, [proposal.Id])).Value;

        unknownHousehold.Error.ShouldBeOfType<Menlo.Lib.Budget.Errors.ProposalNotFoundError>();
        unknownMember.Error.ShouldBeOfType<Menlo.Lib.Budget.Errors.ProposalNotFoundError>();
        json.Lines.ShouldAllBe(l => l.StoredPlanned == null && l.ProposalId == null);
        json.Totals.StoredNetPlanned.ShouldBeNull();
        json.Members.ShouldNotBeNull().ShouldAllBe(m => m.StoredNetPlanned == null);
        previewedAnna.Lines.Single().Planned[5].ShouldBe(2_500m);
        previewedAnna.Lines.Single().StoredPlanned.ShouldNotBeNull()[5].ShouldBe(2_000m);
        previewedHousehold.Lines.Single().Planned[5].ShouldBe(previewedAnna.Lines.Single().Planned[5] + previewedBen.Lines.Single().Planned[5]);
        previewedHousehold.Totals.NetPlanned[5].ShouldBe(previewedAnna.Totals.NetPlanned[5] + previewedBen.Totals.NetPlanned[5]);
        previewedHousehold.Totals.StoredNetPlanned.ShouldNotBeNull()[5].ShouldBe(-4_000m);
        previewedHousehold.Members.ShouldNotBeNull().Single(m => m.MemberId == anna.Id.Value).StoredNetPlanned.ShouldNotBeNull();
    }

    private static async Task<BudgetViewDto> GetAsync(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<BudgetViewDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<int> CreateBudgetAsync(HttpClient client)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return year;
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest(name), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, AddLineRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/lines", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<PayslipDto> CreatePayslipAsync(HttpClient client, int year, User owner)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payslips", new CreatePayslipRequest(owner.Id.Value, "Main job"), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");

    private static async Task RecordAsync(
        PostgresTestWebApplicationFactory factory,
        int year,
        User member,
        Guid lineId,
        int month,
        decimal amount)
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
            [new NewPaymentSplit(new LineId(lineId), null, Money.Create(amount, "ZAR").Value)])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
    }
}

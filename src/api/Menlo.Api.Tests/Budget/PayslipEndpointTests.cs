using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Application.Common;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// The payslip endpoints under <c>/api/budgets/{year}/payslips</c>, and payslip lines, against a real PostgreSQL
/// database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class PayslipEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberAddsAPayslipForAMember()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, new CreatePayslipRequest(wilma.Id.Value, "  Main job "));
        PayslipDto? payslip = await response.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldBeCreated();
        ItShouldPointToThePayslip();
        ItShouldAnswerWithThePayslipAndItsNetPay();
        ItShouldStoreThePayslipAndItsNetPay();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldPointToThePayslip() => response.Headers.Location
            .ShouldBe(new Uri($"/api/budgets/{year}/payslips/{payslip!.Id}", UriKind.Relative));

        void ItShouldAnswerWithThePayslipAndItsNetPay() => payslip.ShouldNotBeNull().ShouldSatisfyAllConditions(
            p => p.OwnerId.ShouldBe(wilma.Id.Value),
            p => p.Name.ShouldBe("Main job"),
            p => p.NetPay.Name.ShouldBe("Main job net pay"),
            p => p.NetPay.Direction.ShouldBe(LineDirection.Income),
            p => p.NetPay.LineType.ShouldBe(LineType.Variable),
            p => p.NetPay.Payers.ShouldBe([new PayerDto(wilma.Id.Value, 100)]),
            p => p.NetPay.Beneficiary.ShouldBe(new BeneficiaryDto(MemberId: wilma.Id.Value)),
            p => p.NetPay.PayslipId.ShouldBeNull(),
            p => p.NetPay.TakesPayments.ShouldBeTrue());

        void ItShouldStoreThePayslipAndItsNetPay() => stored.ShouldSatisfyAllConditions(
            b => b.Payslips.ShouldHaveSingleItem().NetPayLineId.Value.ShouldBe(payslip!.NetPay.Id),
            b => b.Lines.ShouldHaveSingleItem().Id.Value.ShouldBe(payslip!.NetPay.Id),
            b => b.Categories.ShouldHaveSingleItem().Name.ShouldBe("Payslips"));
    }

    [Test]
    public async Task AMemberAddsAPayslipWithItsNetPayInAChosenCategory()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto salary = await AddCategoryAsync(client, year, "Salary");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, new CreatePayslipRequest(wilma.Id.Value, "Main job", salary.Id));
        PayslipDto? payslip = await response.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation);

        ItShouldPutTheNetPayThere();

        void ItShouldPutTheNetPayThere() => payslip.ShouldNotBeNull().NetPay.CategoryId.ShouldBe(salary.Id);
    }

    [Test]
    public async Task AMemberAddsAPayslipThatIsRefused()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage blank = await AddAsync(client, year, new CreatePayslipRequest(wilma.Id.Value, " "));
        HttpResponseMessage stranger = await AddAsync(client, year, new CreatePayslipRequest(Guid.NewGuid(), "Main job"));
        HttpResponseMessage noCategory = await AddAsync(
            client, year, new CreatePayslipRequest(wilma.Id.Value, "Main job", Guid.NewGuid()));
        HttpResponseMessage noBudget = await AddAsync(client, TestYears.Next(), new CreatePayslipRequest(wilma.Id.Value, "Main job"));
        using JsonDocument blankProblem = await ReadProblemAsync(blank);
        using JsonDocument strangerProblem = await ReadProblemAsync(stranger);
        using JsonDocument categoryProblem = await ReadProblemAsync(noCategory);
        using JsonDocument budgetProblem = await ReadProblemAsync(noBudget);

        ItShouldRefuseABlankName();
        ItShouldRefuseAnOwnerWhoHasNotSignedIn();
        ItShouldRefuseAnUnknownCategory();
        ItShouldFindNoBudget();
        (await StoredBudgetAsync(factory, year)).Payslips.ShouldBeEmpty();

        void ItShouldRefuseABlankName() => blank.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => blankProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidPayslipName"));

        void ItShouldRefuseAnOwnerWhoHasNotSignedIn() => stranger.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => strangerProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipOwnerNotAMember"));

        void ItShouldRefuseAnUnknownCategory() => noCategory.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => categoryProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotFound"));

        void ItShouldFindNoBudget() => noBudget.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => budgetProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotFound"));
    }

    [Test]
    public async Task AMemberAddsALineToAPayslipWithTheNamesTheDocumentationShows()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);
        string body = $$"""
            {
              "categoryId": "{{payslip.NetPay.CategoryId}}",
              "name": "Basic salary",
              "direction": "income",
              "lineType": "fixed",
              "payslipId": "{{payslip.Id}}",
              "payslipKind": "earning"
            }
            """;

        HttpResponseMessage response = await client.PostAsync(
            $"/api/budgets/{year}/lines", new StringContent(body, Encoding.UTF8, "application/json"), Cancellation);
        LineDto? line = await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldBeCreated();
        ItShouldAnswerWithThePayslipLineThatTakesNoPayments();
        ItShouldStoreTheLineInThePayslip();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldAnswerWithThePayslipLineThatTakesNoPayments() => line.ShouldNotBeNull().ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBe(payslip.Id),
            l => l.PayslipKind.ShouldBe(PayslipKind.Earning),
            l => l.TakesPayments.ShouldBeFalse(),
            l => l.Payers.ShouldBe([new PayerDto(wilma.Id.Value, 100)]),
            l => l.Beneficiary.ShouldBe(new BeneficiaryDto(MemberId: wilma.Id.Value)));

        void ItShouldStoreTheLineInThePayslip() => stored.Lines.Single(l => l.Id.Value == line!.Id).ShouldSatisfyAllConditions(
            l => l.PayslipId!.Value.Value.ShouldBe(payslip.Id),
            l => l.PayslipKind.ShouldBe(PayslipKind.Earning));
    }

    [Test]
    public async Task AMemberAddsALineToAPayslipThatIsRefused()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);
        AddLineRequest line = PayslipLine(payslip);

        HttpResponseMessage noKind = await AddLineAsync(client, year, line with { PayslipKind = null });
        HttpResponseMessage kindOnly = await AddLineAsync(client, year, line with
        {
            PayslipId = null,
            Payers = [new PayerDto(wilma.Id.Value, 100)],
            Beneficiary = new BeneficiaryDto(Household: true)
        });
        HttpResponseMessage unknown = await AddLineAsync(client, year, line with { PayslipId = Guid.NewGuid() });
        using JsonDocument noKindProblem = await ReadProblemAsync(noKind);
        using JsonDocument kindOnlyProblem = await ReadProblemAsync(kindOnly);
        using JsonDocument unknownProblem = await ReadProblemAsync(unknown);

        ItShouldRefuseAPayslipWithoutAKind();
        ItShouldRefuseAKindWithoutAPayslip();
        ItShouldRefuseAnUnknownPayslip();

        void ItShouldRefuseAPayslipWithoutAKind() => noKind.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => noKindProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidPayslipKind"));

        void ItShouldRefuseAKindWithoutAPayslip() => kindOnly.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => kindOnlyProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidPayslipLine"));

        void ItShouldRefuseAnUnknownPayslip() => unknown.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => unknownProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipNotFound"));
    }

    [Test]
    public async Task AMemberRenamesAPayslip()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);

        HttpResponseMessage renamed = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/payslips/{payslip.Id}", new UpdatePayslipRequest(" Day job "), Cancellation);
        PayslipDto? body = await renamed.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation);
        HttpResponseMessage blank = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/payslips/{payslip.Id}", new UpdatePayslipRequest(" "), Cancellation);
        HttpResponseMessage kept = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/payslips/{payslip.Id}", new UpdatePayslipRequest(null), Cancellation);
        HttpResponseMessage unknown = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/payslips/{Guid.NewGuid()}", new UpdatePayslipRequest("Day job"), Cancellation);
        HttpResponseMessage noBudget = await client.PatchAsJsonAsync(
            $"/api/budgets/{TestYears.Next()}/payslips/{payslip.Id}", new UpdatePayslipRequest("Day job"), Cancellation);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldRenameIt();
        ItShouldRefuseABlankName();
        ItShouldKeepTheNameWhenNoneIsGiven();
        ItShouldFindNoSuchPayslipOrBudget();

        void ItShouldRenameIt() => renamed.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => body.ShouldNotBeNull().Name.ShouldBe("Day job"),
            _ => stored.Payslips.Single().Name.ShouldBe("Day job"),
            _ => stored.Lines.Single(l => l.Id.Value == payslip.NetPay.Id).Name.ShouldBe("Day job net pay"));

        void ItShouldRefuseABlankName() => blank.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        void ItShouldKeepTheNameWhenNoneIsGiven() => kept.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldFindNoSuchPayslipOrBudget()
        {
            unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            noBudget.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    [Test]
    public async Task AMemberAddsAPayslipWhenThePayslipsCategoryAlreadyHasSubcategories()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto payslips = await AddCategoryAsync(client, year, "Payslips");
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Bonuses", payslips.Id), Cancellation)).EnsureSuccessStatusCode();
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, new CreatePayslipRequest(wilma.Id.Value, "Main job"));
        PayslipDto? payslip = await response.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldBeCreated();
        ItShouldPutTheNetPayInASubcategoryOfPayslips();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldPutTheNetPayInASubcategoryOfPayslips() => stored.Categories
            .Single(c => c.Id.Value == payslip.ShouldNotBeNull().NetPay.CategoryId)
            .ParentId!.Value.Value.ShouldBe(payslips.Id);
    }

    [Test]
    public async Task AMemberPutsALineInAPayslipOnEdit()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);
        HttpResponseMessage added = await AddLineAsync(client, year, new AddLineRequest(
            payslip.NetPay.CategoryId,
            "Basic salary",
            LineDirection.Income,
            LineType.Fixed,
            [new PayerDto(wilma.Id.Value, 100)],
            new BeneficiaryDto(MemberId: wilma.Id.Value)));
        LineDto line = (await added.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();

        HttpResponseMessage edited = await EditLineAsync(
            client, year, line.Id, new EditLineRequest(PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning));
        LineDto? body = await edited.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldHaveTakenPaymentsBefore();
        ItShouldAnswerWithThePayslipLineThatTakesNoPayments();
        ItShouldStoreTheChange();

        void ItShouldHaveTakenPaymentsBefore() => line.TakesPayments.ShouldBeTrue();

        void ItShouldAnswerWithThePayslipLineThatTakesNoPayments() => edited.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => body.ShouldNotBeNull().PayslipId.ShouldBe(payslip.Id),
            _ => body!.PayslipKind.ShouldBe(PayslipKind.Earning),
            _ => body!.TakesPayments.ShouldBeFalse());

        void ItShouldStoreTheChange() => stored.Lines.Single(l => l.Id.Value == line.Id).ShouldSatisfyAllConditions(
            l => l.PayslipId!.Value.Value.ShouldBe(payslip.Id),
            l => l.PayslipKind.ShouldBe(PayslipKind.Earning),
            l => l.TakesPayments.ShouldBeFalse());
    }

    [Test]
    public async Task AMemberPutsALineInAPayslipOnEditAndIsRefused()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);
        HttpResponseMessage added = await AddLineAsync(client, year, new AddLineRequest(
            payslip.NetPay.CategoryId,
            "Basic salary",
            LineDirection.Income,
            LineType.Fixed,
            [new PayerDto(wilma.Id.Value, 100)],
            new BeneficiaryDto(MemberId: wilma.Id.Value)));
        Guid line = (await added.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull().Id;

        HttpResponseMessage noKind = await EditLineAsync(client, year, line, new EditLineRequest(PayslipId: payslip.Id));
        HttpResponseMessage kindOnly = await EditLineAsync(client, year, line, new EditLineRequest(PayslipKind: PayslipKind.Tax));
        HttpResponseMessage unknown = await EditLineAsync(
            client, year, line, new EditLineRequest(PayslipId: Guid.NewGuid(), PayslipKind: PayslipKind.Tax));
        using JsonDocument noKindProblem = await ReadProblemAsync(noKind);
        using JsonDocument kindOnlyProblem = await ReadProblemAsync(kindOnly);
        using JsonDocument unknownProblem = await ReadProblemAsync(unknown);

        ItShouldRefuseAPayslipWithoutAKind();
        ItShouldRefuseAKindWithoutAPayslip();
        ItShouldRefuseAnUnknownPayslip();

        void ItShouldRefuseAPayslipWithoutAKind() => noKind.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => noKindProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidPayslipKind"));

        void ItShouldRefuseAKindWithoutAPayslip() => kindOnly.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => kindOnlyProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidPayslipLine"));

        void ItShouldRefuseAnUnknownPayslip() => unknown.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => unknownProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipNotFound"));
    }

    [Test]
    public async Task TheDatabaseKeepsAPayslipAndItsKindTogether()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);
        Guid netPay = payslip.NetPay.Id;
        Guid payslipId = payslip.Id;

        using IServiceScope scope = factory.Services.CreateScope();
        MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        Exception? kindOnly = await CaptureAsync(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE budget.lines SET payslip_kind = 'Tax' WHERE id = {netPay}", Cancellation));
        Exception? payslipOnly = await CaptureAsync(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE budget.lines SET payslip_id = {payslipId} WHERE id = {netPay}", Cancellation));
        int both = await context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE budget.lines SET payslip_id = {payslipId}, payslip_kind = 'Tax' WHERE id = {netPay}", Cancellation);

        ItShouldRefuseAKindWithoutAPayslip();
        ItShouldRefuseAPayslipWithoutAKind();
        ItShouldAllowBoth();

        void ItShouldRefuseAKindWithoutAPayslip() => kindOnly.ShouldBeOfType<PostgresException>()
            .ConstraintName.ShouldBe("ck_lines_payslip_and_kind_together");

        void ItShouldRefuseAPayslipWithoutAKind() => payslipOnly.ShouldBeOfType<PostgresException>()
            .ConstraintName.ShouldBe("ck_lines_payslip_and_kind_together");

        void ItShouldAllowBoth() => both.ShouldBe(1);
    }

    [Test]
    public async Task AMemberRemovesAPayslipWithOnlyItsNetPay()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/payslips/{payslip.Id}", Cancellation);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldRemoveItWithItsNetPay();

        void ItShouldRemoveItWithItsNetPay() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            _ => stored.Payslips.ShouldBeEmpty(),
            _ => stored.Lines.ShouldBeEmpty());
    }

    [Test]
    public async Task AMemberRemovesAPayslipWhoseNetPayHasAPayment()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);
        await RecordPaymentAsync(factory, year, payslip.NetPay.Id, wilma);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/payslips/{payslip.Id}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldRefuseBecauseTheNetPayIsInUse();
        ItShouldKeepThePayslipAndItsNetPay();

        void ItShouldRefuseBecauseTheNetPayIsInUse() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.LineInUse"));

        void ItShouldKeepThePayslipAndItsNetPay() => stored.ShouldSatisfyAllConditions(
            b => b.Payslips.ShouldHaveSingleItem(),
            b => b.Lines.ShouldHaveSingleItem());
    }

    [Test]
    public async Task AMemberRemovesAPayslipWhoseNetPayHasAnAmountPlannedInAFrozenMonth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory january = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient early = await january.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await early.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User wilma = await NewMemberAsync(january);
        PayslipDto payslip = await CreatePayslipAsync(early, year, wilma);
        // A commit on the net pay would be recalculated from the payslip's lines (none here), so the amount is an override
        (await early.PutAsJsonAsync(
            $"/api/budgets/{year}/lines/{payslip.NetPay.Id}/overrides/1",
            new OverrideRequest(20000m),
            Cancellation)).EnsureSuccessStatusCode();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient later = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await later.DeleteAsync($"/api/budgets/{year}/payslips/{payslip.Id}", Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using JsonDocument problem = await ReadProblemAsync(response);
        BudgetAggregate stored = await StoredBudgetAsync(may, year);

        ItShouldRefuseBecauseTheNetPayIsInUse();
        ItShouldKeepTheNetPayWithItsPlannedAmount();

        void ItShouldRefuseBecauseTheNetPayIsInUse() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.LineInUse"));

        void ItShouldKeepTheNetPayWithItsPlannedAmount() => stored.ShouldSatisfyAllConditions(
            b => b.Payslips.ShouldHaveSingleItem(),
            b => b.Lines.ShouldHaveSingleItem().PlannedAmounts.ShouldNotBeEmpty());
    }

    [Test]
    public async Task AMemberRemovesAPayslipThatStillHasLines()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);
        (await AddLineAsync(client, year, PayslipLine(payslip))).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/payslips/{payslip.Id}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);
        HttpResponseMessage unknown = await client.DeleteAsync($"/api/budgets/{year}/payslips/{Guid.NewGuid()}", Cancellation);
        HttpResponseMessage noBudget = await client.DeleteAsync($"/api/budgets/{TestYears.Next()}/payslips/{payslip.Id}", Cancellation);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldRefuseAndKeepEverything();
        ItShouldFindNoSuchPayslipOrBudget();

        void ItShouldRefuseAndKeepEverything() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipHasLines"),
            _ => stored.Payslips.ShouldHaveSingleItem(),
            _ => stored.Lines.Count.ShouldBe(2));

        void ItShouldFindNoSuchPayslipOrBudget()
        {
            unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            noBudget.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory on = fixture.CreateFactory(BudgetOn);
        using HttpClient onClient = await on.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(onClient);
        User wilma = await NewMemberAsync(on);
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient offClient = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await AddAsync(offClient, year, new CreatePayslipRequest(wilma.Id.Value, "Main job"));

        ItShouldNotAddAPayslip();
        (await StoredBudgetAsync(on, year)).Payslips.ShouldBeEmpty();

        void ItShouldNotAddAPayslip() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInAddsAPayslip()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/budgets/2027/payslips", new CreatePayslipRequest(Guid.NewGuid(), "Main job"), Cancellation);

        ItShouldTurnThemAway();

        void ItShouldTurnThemAway() => response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task ACommitToPayslipLinesPlansTheNetPayAndTheTaxableIncomeIsRead()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        PayslipDto payslip = await CreatePayslipAsync(client, year, wilma);
        (PayslipKind Kind, decimal Amount)[] figures =
        [
            (PayslipKind.Earning, 45_000), (PayslipKind.CompanyContribution, 6_000),
            (PayslipKind.DeductionBeforeTax, 2_000), (PayslipKind.Tax, 6_500), (PayslipKind.DeductionAfterTax, 1_000)
        ];
        List<LineAmountDto> amounts = [];
        foreach ((PayslipKind kind, decimal amount) in figures)
        {
            HttpResponseMessage added = await AddLineAsync(
                client, year, PayslipLine(payslip) with { Name = kind.ToString(), PayslipKind = kind });
            added.EnsureSuccessStatusCode();
            LineDto line = (await added.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
            amounts.Add(new LineAmountDto(line.Id, amount));
        }

        HttpResponseMessage commit = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits", new CommitRequest(1, amounts), Cancellation);
        HttpResponseMessage read = await client.GetAsync($"/api/budgets/{year}/payslips/{payslip.Id}", Cancellation);
        PayslipDto? after = await read.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation);

        ItShouldCommit();
        ItShouldPlanTheNetPayInEveryMonth();
        ItShouldReadTheTaxableIncomeInEveryMonth();

        void ItShouldCommit() => commit.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldPlanTheNetPayInEveryMonth() => after.ShouldNotBeNull().NetPayPlan
            .ShouldSatisfyAllConditions(
                plan => plan.Count.ShouldBe(12),
                plan => plan.ShouldAllBe(m => m.Amount == 35_500m));

        void ItShouldReadTheTaxableIncomeInEveryMonth() => after.ShouldNotBeNull().TaxableIncome
            .ShouldSatisfyAllConditions(
                income => income.Count.ShouldBe(12),
                income => income.ShouldAllBe(m => m.Amount == 49_000m));
    }

    [Test]
    public async Task ReadingAPayslipThatIsNotInTheBudgetIsNotFound()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/payslips/{Guid.NewGuid()}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static AddLineRequest PayslipLine(PayslipDto payslip) => new(
        payslip.NetPay.CategoryId,
        "Basic salary",
        LineDirection.Income,
        LineType.Fixed,
        null,
        null,
        PayslipId: payslip.Id,
        PayslipKind: PayslipKind.Earning);

    private static async Task RecordPaymentAsync(PostgresTestWebApplicationFactory factory, int year, Guid lineId, User member)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        Money amount = Money.Create(120m, "ZAR").Value;
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.IncomePayment,
            new DateOnly(year, 3, 14),
            amount,
            member.Id,
            null,
            [new NewPaymentSplit(new LineId(lineId), null, amount)])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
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

    private static async Task<PayslipDto> CreatePayslipAsync(HttpClient client, int year, User owner)
    {
        HttpResponseMessage response = await AddAsync(client, year, new CreatePayslipRequest(owner.Id.Value, "Main job"));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<Exception?> CaptureAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static Task<HttpResponseMessage> EditLineAsync(HttpClient client, int year, Guid lineId, EditLineRequest request) =>
        client.PatchAsJsonAsync($"/api/budgets/{year}/lines/{lineId}", request, Json, Cancellation);

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int year, CreatePayslipRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/payslips", request, Cancellation);

    private static Task<HttpResponseMessage> AddLineAsync(HttpClient client, int year, AddLineRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines", request, Cancellation);

    private static async Task<BudgetAggregate> StoredBudgetAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync(Cancellation);
        return string.IsNullOrWhiteSpace(body)
            ? throw new InvalidOperationException($"Expected a problem body but got {(int)response.StatusCode} {response.StatusCode} with none.")
            : JsonDocument.Parse(body);
    }
}

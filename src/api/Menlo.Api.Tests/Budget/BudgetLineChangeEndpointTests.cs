using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>PATCH</c> and <c>DELETE /api/budgets/{year}/lines/{lineId}</c> against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetLineChangeEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberEditsALine()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        User pieter = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage response = await PatchAsync(client, year, line.Id, new EditLineRequest(
            Name: "  Water and sewage ",
            LineType: LineType.Provision,
            Payers: [new PayerDto(wilma.Id.Value, 70), new PayerDto(pieter.Id.Value, 30)],
            Beneficiary: new BeneficiaryDto(MemberId: pieter.Id.Value),
            CanBeCut: true));
        LineDto? edited = await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        Line stored = (await StoredLinesAsync(factory, year)).ShouldHaveSingleItem();

        ItShouldAnswerWithTheEditedLine();
        ItShouldStoreTheEdit();
        ItShouldKeepTheDirection();

        void ItShouldAnswerWithTheEditedLine() => response.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldStoreTheEdit() => stored.ShouldSatisfyAllConditions(
            l => l.Name.ShouldBe("Water and sewage"),
            l => l.LineType.ShouldBe(LineType.Provision),
            l => l.CanBeCut.ShouldBeTrue(),
            l => l.Beneficiary.MemberId.ShouldBe(pieter.Id),
            l => l.Payers.Select(p => (p.UserId.Value, p.Percent)).ShouldBe(
                [(wilma.Id.Value, 70), (pieter.Id.Value, 30)], ignoreOrder: true));

        void ItShouldKeepTheDirection() => edited.ShouldNotBeNull().ShouldSatisfyAllConditions(
            l => l.Id.ShouldBe(line.Id),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.Name.ShouldBe("Water and sewage"));
    }

    [Test]
    public async Task AMemberChangesOnlyTheSharesOfTheSamePayers()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        User pieter = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma, pieter);

        HttpResponseMessage response = await PatchAsync(client, year, line.Id, new EditLineRequest(
            Payers: [new PayerDto(wilma.Id.Value, 20), new PayerDto(pieter.Id.Value, 80)]));
        Line stored = (await StoredLinesAsync(factory, year)).ShouldHaveSingleItem();

        ItShouldBeOk();
        ItShouldStoreTheNewShares();

        void ItShouldBeOk() => response.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldStoreTheNewShares() => stored.Payers.Select(p => (p.UserId.Value, p.Percent)).ShouldBe(
            [(wilma.Id.Value, 20), (pieter.Id.Value, 80)], ignoreOrder: true);
    }

    [Test]
    public async Task AMemberMovesALineToAnotherCategory()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, new AddCategoryRequest("Home"));
        CategoryDto electricity = await AddCategoryAsync(client, year, new AddCategoryRequest("Electricity", home.Id));
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage response = await PatchAsync(client, year, line.Id, new EditLineRequest(CategoryId: electricity.Id));
        Line stored = (await StoredLinesAsync(factory, year)).ShouldHaveSingleItem();

        ItShouldMoveTheLine();
        ItShouldKeepItsIdentity();

        void ItShouldMoveTheLine() => response.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldKeepItsIdentity() => stored.ShouldSatisfyAllConditions(
            l => l.Id.Value.ShouldBe(line.Id),
            l => l.CategoryId.Value.ShouldBe(electricity.Id));
    }

    [Test]
    public async Task AMemberMovesALineToACategoryThatCannotHoldIt()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, new AddCategoryRequest("Home"));
        await AddCategoryAsync(client, year, new AddCategoryRequest("Electricity", home.Id));
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage hasSubcategories = await PatchAsync(client, year, line.Id, new EditLineRequest(CategoryId: home.Id));
        using JsonDocument problem = await ReadProblemAsync(hasSubcategories);
        HttpResponseMessage unknown = await PatchAsync(client, year, line.Id, new EditLineRequest(CategoryId: Guid.NewGuid()));
        Line stored = (await StoredLinesAsync(factory, year)).ShouldHaveSingleItem();

        ItShouldRefuseACategoryWithSubcategories();
        ItShouldRefuseAnUnknownCategory();
        ItShouldLeaveTheLineWhereItWas();

        void ItShouldRefuseACategoryWithSubcategories() => hasSubcategories.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotLowestLevel"));

        void ItShouldRefuseAnUnknownCategory() => unknown.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldLeaveTheLineWhereItWas() => stored.CategoryId.Value.ShouldBe(water.Id);
    }

    [Test]
    public async Task AMemberEditsALineWithSomethingWrong()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage blankName = await PatchAsync(client, year, line.Id, new EditLineRequest(Name: " "));
        HttpResponseMessage badShares = await PatchAsync(
            client, year, line.Id, new EditLineRequest(Payers: [new PayerDto(wilma.Id.Value, 50)]));
        HttpResponseMessage neverSignedIn = await PatchAsync(
            client, year, line.Id, new EditLineRequest(Payers: [new PayerDto(Guid.NewGuid(), 100)]));
        HttpResponseMessage twoBeneficiaries = await PatchAsync(
            client, year, line.Id, new EditLineRequest(Beneficiary: new BeneficiaryDto(MemberId: wilma.Id.Value, Household: true)));
        HttpResponseMessage unknownTag = await PatchAsync(
            client, year, line.Id, new EditLineRequest(Beneficiary: new BeneficiaryDto(TagId: Guid.NewGuid())));
        Line stored = (await StoredLinesAsync(factory, year)).ShouldHaveSingleItem();

        ItShouldRefuseEach();
        ItShouldChangeNothing();

        void ItShouldRefuseEach()
        {
            blankName.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            badShares.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            neverSignedIn.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            twoBeneficiaries.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            unknownTag.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        void ItShouldChangeNothing() => stored.Name.ShouldBe("Municipal water");
    }

    [Test]
    public async Task AMemberEditsALineTheBudgetDoesNotHave()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, _) = await CreateBudgetWithCategoryAsync(client);

        HttpResponseMessage noLine = await PatchAsync(client, year, Guid.NewGuid(), new EditLineRequest(Name: "Rates"));
        using JsonDocument problem = await ReadProblemAsync(noLine);
        HttpResponseMessage noBudget = await PatchAsync(client, TestYears.Next(), Guid.NewGuid(), new EditLineRequest(Name: "Rates"));

        ItShouldNotFindTheLine();
        ItShouldNotFindTheBudget();

        void ItShouldNotFindTheLine() => noLine.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"));

        void ItShouldNotFindTheBudget() => noBudget.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task AMemberEditsALineWithAnEmptyBody()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage response = await client.PatchAsync(
            $"/api/budgets/{year}/lines/{line.Id}", new StringContent("", Encoding.UTF8, "application/json"), Cancellation);

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AMemberSwitchesATagBeneficiaryToHousehold()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/beneficiary-tags", new { name = $"Tag {Guid.NewGuid():N}" }, Cancellation);
        BeneficiaryTagDto tag = (await created.Content.ReadFromJsonAsync<BeneficiaryTagDto>(Json, Cancellation)).ShouldNotBeNull();
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);
        (await PatchAsync(client, year, line.Id, new EditLineRequest(Beneficiary: new BeneficiaryDto(TagId: tag.Id))))
            .EnsureSuccessStatusCode();

        HttpResponseMessage response = await PatchAsync(
            client, year, line.Id, new EditLineRequest(Beneficiary: new BeneficiaryDto(Household: true)));
        Line stored = (await StoredLinesAsync(factory, year)).ShouldHaveSingleItem();

        ItShouldAccept();
        ItShouldStoreTheHouseholdAsTheBeneficiary();

        void ItShouldAccept() => response.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldStoreTheHouseholdAsTheBeneficiary() => stored.Beneficiary.ShouldSatisfyAllConditions(
            b => b.Kind.ShouldBe(BeneficiaryKind.Household),
            b => b.TagId.ShouldBeNull(),
            b => b.MemberId.ShouldBeNull());
    }

    [Test]
    public async Task AMemberEditsALineWithANullName()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage response = await client.PatchAsync(
            $"/api/budgets/{year}/lines/{line.Id}",
            new StringContent("""{"name":null,"canBeCut":true}""", Encoding.UTF8, "application/json"),
            Cancellation);
        Line stored = (await StoredLinesAsync(factory, year)).ShouldHaveSingleItem();

        ItShouldAccept();
        ItShouldLeaveTheNameAsItWas();

        void ItShouldAccept() => response.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldLeaveTheNameAsItWas() => stored.ShouldSatisfyAllConditions(
            l => l.Name.ShouldBe(line.Name),
            l => l.CanBeCut.ShouldBeTrue());
    }

    [Test]
    public async Task AMemberEditsALineWithADirectionInTheBody()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage response = await client.PatchAsync(
            $"/api/budgets/{year}/lines/{line.Id}",
            new StringContent("""{"direction":"income","name":"Renamed"}""", Encoding.UTF8, "application/json"),
            Cancellation);
        Line stored = (await StoredLinesAsync(factory, year)).ShouldHaveSingleItem();

        ItShouldIgnoreTheDirection();

        void ItShouldIgnoreTheDirection() => stored.ShouldSatisfyAllConditions(
            _ => response.StatusCode.ShouldBe(HttpStatusCode.OK),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.Name.ShouldBe("Renamed"));
    }

    [Test]
    public async Task AMemberPutsALineWithAPaymentInAPayslip()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);
        PayslipDto payslip = await AddPayslipAsync(client, year, wilma);
        await RecordPaymentAsync(factory, year, line.Id, wilma);

        HttpResponseMessage response = await PatchAsync(
            client, year, line.Id, new EditLineRequest(PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning));
        using JsonDocument problem = await ReadProblemAsync(response);
        Line stored = (await StoredLinesAsync(factory, year)).Single(l => l.Id == new LineId(line.Id));

        ItShouldRefuseBecauseTheLineHasPayments();
        ItShouldLeaveTheLineAsItWas();

        void ItShouldRefuseBecauseTheLineHasPayments() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipLineHasPayments"));

        void ItShouldLeaveTheLineAsItWas() => stored.ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBeNull(),
            l => l.TakesPayments.ShouldBeTrue());
    }

    [Test]
    public async Task AMemberPutsAPayslipLineInAnotherPayslip()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);
        PayslipDto main = await AddPayslipAsync(client, year, wilma);
        PayslipDto side = await AddPayslipAsync(client, year, wilma, "Side job");
        (await PatchAsync(client, year, line.Id, new EditLineRequest(PayslipId: main.Id, PayslipKind: PayslipKind.Earning)))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        HttpResponseMessage moved = await PatchAsync(
            client, year, line.Id, new EditLineRequest(PayslipId: side.Id, PayslipKind: PayslipKind.Earning));
        using JsonDocument problem = await ReadProblemAsync(moved);
        HttpResponseMessage kept = await PatchAsync(
            client, year, line.Id, new EditLineRequest(PayslipId: main.Id, PayslipKind: PayslipKind.Tax));
        Line stored = (await StoredLinesAsync(factory, year)).Single(l => l.Id == new LineId(line.Id));

        ItShouldRefuseTheMoveAndSayHowToFixIt();
        ItShouldAcceptTheSamePayslip();

        void ItShouldRefuseTheMoveAndSayHowToFixIt() => moved.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipLineCannotMove"));

        void ItShouldAcceptTheSamePayslip() => stored.ShouldSatisfyAllConditions(
            _ => kept.StatusCode.ShouldBe(HttpStatusCode.OK),
            l => l.PayslipId.ShouldBe(new PayslipId(main.Id)),
            l => l.PayslipKind.ShouldBe(PayslipKind.Tax));
    }

    [Test]
    public async Task AMemberPutsALineForARentalUnitInAPayslip()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto recovery) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        HttpResponseMessage unitResponse = await client.PostAsJsonAsync(
            "/api/rental-units", new CreateRentalUnitRequest($"Unit {Guid.NewGuid():N}"), Cancellation);
        unitResponse.EnsureSuccessStatusCode();
        RentalUnitDto unit = (await unitResponse.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage added = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                recovery.Id, "Utility recovery", LineDirection.Income, LineType.Variable,
                [new PayerDto(wilma.Id.Value, 100)], new BeneficiaryDto(Household: true), RentalUnitId: unit.Id),
            Cancellation);
        added.EnsureSuccessStatusCode();
        LineDto line = (await added.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
        PayslipDto payslip = await AddPayslipAsync(client, year, wilma);

        HttpResponseMessage response = await PatchAsync(
            client, year, line.Id, new EditLineRequest(PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning));
        using JsonDocument problem = await ReadProblemAsync(response);
        Line stored = (await StoredLinesAsync(factory, year)).Single(l => l.Id == new LineId(line.Id));

        ItShouldRefuseBecauseTheLineIsForARentalUnit();
        ItShouldLeaveTheLineAsItWas();

        void ItShouldRefuseBecauseTheLineIsForARentalUnit() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipLineHasRentalUnit"));

        void ItShouldLeaveTheLineAsItWas() => stored.ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBeNull(),
            l => l.RentalUnitId.ShouldBe(new RentalUnitId(unit.Id)));
    }

    [Test]
    public async Task AMemberRemovesALine()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);
        LineDto kept = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/lines/{line.Id}", Cancellation);
        List<Line> stored = await StoredLinesAsync(factory, year);

        ItShouldAnswerWithNoContent();
        ItShouldRemoveOnlyThatLine();
        await ItShouldRemoveItsPayers(factory);

        void ItShouldAnswerWithNoContent() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldRemoveOnlyThatLine() => stored.ShouldHaveSingleItem().Id.Value.ShouldBe(kept.Id);

        async Task ItShouldRemoveItsPayers(PostgresTestWebApplicationFactory f)
        {
            using IServiceScope scope = f.Services.CreateScope();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            (await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation))
                .Lines.SelectMany(l => l.Payers).Count().ShouldBe(1);
        }
    }

    [Test]
    public async Task AMemberRemovesALineTwice()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);
        (await client.DeleteAsync($"/api/budgets/{year}/lines/{line.Id}", Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage again = await client.DeleteAsync($"/api/budgets/{year}/lines/{line.Id}", Cancellation);
        HttpResponseMessage noBudget = await client.DeleteAsync($"/api/budgets/{TestYears.Next()}/lines/{line.Id}", Cancellation);

        ItShouldNotFindTheLine();
        ItShouldNotFindTheBudget();

        void ItShouldNotFindTheLine() => again.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        void ItShouldNotFindTheBudget() => noBudget.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task AMemberRemovesALineThatIsInUse(bool hasPayments, bool hasFrozenPlannedAmount)
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            BudgetOn,
            configureServices: services => services.AddScoped<ILineUsage>(
                _ => new FixedUsage(new LineUsage(hasPayments, hasFrozenPlannedAmount, hasPayments))));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/lines/{line.Id}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);
        List<Line> stored = await StoredLinesAsync(factory, year);

        ItShouldRefuseWithTheReason();
        ItShouldKeepTheLine();

        void ItShouldRefuseWithTheReason() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.LineInUse"),
            _ => problem.RootElement.GetProperty("detail").GetString().ShouldNotBeNullOrWhiteSpace());

        void ItShouldKeepTheLine() => stored.ShouldHaveSingleItem();
    }

    [Test]
    public async Task AMemberRemovesALineThatHasAPayment()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client);
        User wilma = await NewMemberAsync(factory);
        LineDto line = await AddLineAsync(client, year, water.Id, wilma);
        await RecordPaymentAsync(factory, year, line.Id, wilma);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/lines/{line.Id}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);
        List<Line> stored = await StoredLinesAsync(factory, year);

        ItShouldRefuseBecauseTheLineIsInUse();
        ItShouldKeepTheLine();

        void ItShouldRefuseBecauseTheLineIsInUse() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.LineInUse"));

        void ItShouldKeepTheLine() => stored.ShouldHaveSingleItem();
    }

    [Test]
    public async Task AMemberRemovesALineWithAnAmountPlannedInAFrozenMonth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory january = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient early = await january.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await early.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        CategoryDto water = await AddCategoryAsync(early, year, new AddCategoryRequest("Water"));
        User wilma = await NewMemberAsync(january);
        LineDto line = await AddLineAsync(early, year, water.Id, wilma);
        (await early.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(1, [new LineAmountDto(line.Id, 1000m)]),
            Cancellation)).EnsureSuccessStatusCode();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient later = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await later.DeleteAsync($"/api/budgets/{year}/lines/{line.Id}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);
        List<Line> stored = await StoredLinesAsync(may, year);

        ItShouldRefuseBecauseTheLineIsInUse();
        ItShouldKeepTheLine();

        void ItShouldRefuseBecauseTheLineIsInUse() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.LineInUse"));

        void ItShouldKeepTheLine() => stored.ShouldHaveSingleItem();
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory on = fixture.CreateFactory(BudgetOn);
        using HttpClient onClient = await on.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(onClient);
        User wilma = await NewMemberAsync(on);
        LineDto line = await AddLineAsync(onClient, year, water.Id, wilma);
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient offClient = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage edit = await PatchAsync(offClient, year, line.Id, new EditLineRequest(Name: "Rates"));
        HttpResponseMessage remove = await offClient.DeleteAsync($"/api/budgets/{year}/lines/{line.Id}", Cancellation);
        Line stored = (await StoredLinesAsync(on, year)).ShouldHaveSingleItem();

        ItShouldChangeNothing();

        void ItShouldChangeNothing()
        {
            edit.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            remove.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            stored.Name.ShouldBe("Municipal water");
        }
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInChangesALine()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string path = $"/api/budgets/2027/lines/{Guid.NewGuid()}";

        HttpResponseMessage edit = await client.PatchAsJsonAsync(path, new EditLineRequest(Name: "Rates"), Cancellation);
        HttpResponseMessage remove = await client.DeleteAsync(path, Cancellation);

        ItShouldTurnThemAway();

        void ItShouldTurnThemAway()
        {
            edit.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            remove.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    private sealed class FixedUsage(LineUsage usage) : ILineUsage
    {
        public Task<LineUsage> OfAsync(LineId lineId, CancellationToken cancellationToken) => Task.FromResult(usage);
    }

    private static async Task<(int Year, CategoryDto Category)> CreateBudgetWithCategoryAsync(HttpClient client)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return (year, await AddCategoryAsync(client, year, new AddCategoryRequest("Water")));
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, AddCategoryRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, Guid categoryId, User payer, User? secondPayer = null)
    {
        IReadOnlyList<PayerDto> payers = secondPayer is null
            ? [new PayerDto(payer.Id.Value, 100)]
            : [new PayerDto(payer.Id.Value, 50), new PayerDto(secondPayer.Id.Value, 50)];
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                categoryId, "Municipal water", LineDirection.Expense, LineType.Variable, payers, new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<PayslipDto> AddPayslipAsync(HttpClient client, int year, User owner, string name = "Main job")
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payslips", new CreatePayslipRequest(owner.Id.Value, name), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> PatchAsync(HttpClient client, int year, Guid lineId, EditLineRequest request) =>
        client.PatchAsJsonAsync($"/api/budgets/{year}/lines/{lineId}", request, Json, Cancellation);

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");

    private static async Task RecordPaymentAsync(PostgresTestWebApplicationFactory factory, int year, Guid lineId, User member)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        Money amount = Money.Create(120m, "ZAR").Value;
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(year, 3, 14),
            amount,
            member.Id,
            null,
            [new NewPaymentSplit(new LineId(lineId), null, amount)])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
    }

    private static async Task<List<Line>> StoredLinesAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets
            .AsNoTracking()
            .SingleAsync(b => b.Year == year, Cancellation);
        return budget.Lines.ToList();
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
}

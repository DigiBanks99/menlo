using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>POST /api/budgets/{year}/lines</c> against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetLineEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // The database is shared by the whole test session and holds one budget per year, so each test takes years no
    // other test uses
    private static int _lastYear = Random.Shared.Next(1000, 5000);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static int UnusedYear() => Interlocked.Increment(ref _lastYear);

    [Test]
    public async Task AMemberAddsALine()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);
        User pieter = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(water.Id, wilma) with
        {
            Name = "  Municipal water ",
            Direction = LineDirection.Expense,
            LineType = LineType.Variable,
            Payers = [new PayerDto(wilma.Id.Value, 60), new PayerDto(pieter.Id.Value, 40)],
            Beneficiary = new BeneficiaryDto(Household: true),
            CanBeCut = true
        });
        LineDto? line = await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        List<Line> stored = await StoredLinesAsync(factory, year);

        ItShouldBeCreated();
        ItShouldPointToTheLine();
        ItShouldAnswerWithTheLine();
        ItShouldStoreTheLine();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldPointToTheLine() => response.Headers.Location
            .ShouldBe(new Uri($"/api/budgets/{year}/lines/{line!.Id}", UriKind.Relative));

        void ItShouldAnswerWithTheLine() => line.ShouldNotBeNull().ShouldSatisfyAllConditions(
            l => l.Id.ShouldNotBe(Guid.Empty),
            l => l.CategoryId.ShouldBe(water.Id),
            l => l.Name.ShouldBe("Municipal water"),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.LineType.ShouldBe(LineType.Variable),
            l => l.CanBeCut.ShouldBeTrue(),
            l => l.Beneficiary.ShouldBe(new BeneficiaryDto(Household: true)),
            l => l.Payers.Select(p => (p.UserId, p.Percent)).ShouldBe(
                [(wilma.Id.Value, 60), (pieter.Id.Value, 40)], ignoreOrder: true));

        void ItShouldStoreTheLine() => stored.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            l => l.Id.Value.ShouldBe(line!.Id),
            l => l.Name.ShouldBe("Municipal water"),
            l => l.Payers.Count.ShouldBe(2));
    }

    [Test]
    public async Task AMemberAddsALineWithTheNamesTheDocumentationShows()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto salary) = await CreateBudgetWithCategoryAsync(client, "Salary");
        User wilma = await NewMemberAsync(factory);
        string body = $$"""
            {
              "categoryId": "{{salary.Id}}",
              "name": "Net pay",
              "direction": "income",
              "lineType": "fixed",
              "payers": [{ "userId": "{{wilma.Id.Value}}", "percent": 100 }],
              "beneficiary": { "memberId": "{{wilma.Id.Value}}" }
            }
            """;

        HttpResponseMessage response = await client.PostAsync(
            $"/api/budgets/{year}/lines", new StringContent(body, Encoding.UTF8, "application/json"), Cancellation);
        LineDto? line = await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);

        ItShouldBeCreated();
        ItShouldReadTheNames();
        ItShouldLeaveCanBeCutOff();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldReadTheNames() => line.ShouldNotBeNull().ShouldSatisfyAllConditions(
            l => l.Direction.ShouldBe(LineDirection.Income),
            l => l.LineType.ShouldBe(LineType.Fixed),
            l => l.Beneficiary.ShouldBe(new BeneficiaryDto(MemberId: wilma.Id.Value)));

        void ItShouldLeaveCanBeCutOff() => line!.CanBeCut.ShouldBeFalse();
    }

    [Test]
    public async Task AMemberAddsALineForATag()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto school) = await CreateBudgetWithCategoryAsync(client, "School");
        User wilma = await NewMemberAsync(factory);
        BeneficiaryTagDto tag = await CreateTagAsync(client);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(school.Id, wilma) with
        {
            Beneficiary = new BeneficiaryDto(TagId: tag.Id)
        });
        LineDto? line = await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);

        ItShouldBeCreated();
        ItShouldBeForTheTag();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldBeForTheTag() => line.ShouldNotBeNull().Beneficiary.ShouldBe(new BeneficiaryDto(TagId: tag.Id));
    }

    [Test]
    public async Task AMemberAddsALineToASubcategory()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto home) = await CreateBudgetWithCategoryAsync(client, "Home");
        CategoryDto electricity = await AddCategoryAsync(client, year, new AddCategoryRequest("Electricity", home.Id));
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(electricity.Id, wilma));

        ItShouldBeCreated();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Test]
    public async Task AMemberAddsALineToACategoryThatHasSubcategories()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto home) = await CreateBudgetWithCategoryAsync(client, "Home");
        await AddCategoryAsync(client, year, new AddCategoryRequest("Electricity", home.Id));
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(home.Id, wilma));
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldAddNothing(factory, year);

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotLowestLevel"));
    }

    [Test]
    public async Task AMemberAddsALineToACategoryTheBudgetDoesNotHave()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, _) = await CreateBudgetWithCategoryAsync(client, "Water");
        (_, CategoryDto elsewhere) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage unknown = await AddAsync(client, year, ValidLine(Guid.NewGuid(), wilma));
        using JsonDocument unknownProblem = await ReadProblemAsync(unknown);
        HttpResponseMessage otherBudgets = await AddAsync(client, year, ValidLine(elsewhere.Id, wilma));

        ItShouldRefuseAnUnknownCategory();
        ItShouldRefuseAnotherBudgetsCategory();

        void ItShouldRefuseAnUnknownCategory() => unknown.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => unknownProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotFound"));

        void ItShouldRefuseAnotherBudgetsCategory() => otherBudgets.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Test]
    public async Task AMemberAddsALineWhosePayersDoNotAddToOneHundred()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);
        User pieter = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(water.Id, wilma) with
        {
            Payers = [new PayerDto(wilma.Id.Value, 60), new PayerDto(pieter.Id.Value, 30)]
        });
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldAddNothing(factory, year);

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidPayers"));
    }

    [Test]
    public async Task AMemberAddsALineWithoutPayers()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage none = await AddAsync(client, year, ValidLine(water.Id, wilma) with { Payers = [] });
        HttpResponseMessage left = await AddAsync(client, year, ValidLine(water.Id, wilma) with { Payers = null });

        ItShouldRefuseAnEmptyList();
        ItShouldRefuseALeftOutList();

        void ItShouldRefuseAnEmptyList() => none.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        void ItShouldRefuseALeftOutList() => left.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AMemberAddsALineWithAPayerWhoHasNotSignedIn()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(water.Id, wilma) with
        {
            Payers = [new PayerDto(wilma.Id.Value, 50), new PayerDto(Guid.NewGuid(), 50)]
        });
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldAddNothing(factory, year);

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayerNotAMember"));
    }

    [Test]
    public async Task AMemberAddsALineForAMemberWhoHasNotSignedIn()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(water.Id, wilma) with
        {
            Beneficiary = new BeneficiaryDto(MemberId: Guid.NewGuid())
        });
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.BeneficiaryNotAMember"));
    }

    [Test]
    public async Task AMemberAddsALineForATagThatDoesNotExist()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(water.Id, wilma) with
        {
            Beneficiary = new BeneficiaryDto(TagId: Guid.NewGuid())
        });
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.BeneficiaryTagNotFound"));
    }

    [Test]
    public async Task AMemberAddsALineWithoutExactlyOneBeneficiary()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage none = await AddAsync(client, year, ValidLine(water.Id, wilma) with { Beneficiary = new BeneficiaryDto() });
        using JsonDocument problem = await ReadProblemAsync(none);
        HttpResponseMessage twoOfThem = await AddAsync(client, year, ValidLine(water.Id, wilma) with
        {
            Beneficiary = new BeneficiaryDto(MemberId: wilma.Id.Value, Household: true)
        });
        HttpResponseMessage left = await AddAsync(client, year, ValidLine(water.Id, wilma) with { Beneficiary = null });

        ItShouldRefuseNone();
        ItShouldRefuseMoreThanOne();
        ItShouldRefuseALeftOutBeneficiary();

        void ItShouldRefuseNone() => none.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidBeneficiary"));

        void ItShouldRefuseMoreThanOne() => twoOfThem.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        void ItShouldRefuseALeftOutBeneficiary() => left.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task AMemberAddsALineWithoutAName(string? name)
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(water.Id, wilma) with { Name = name });
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldAddNothing(factory, year);

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidLineName"));
    }

    [Test]
    public async Task AMemberAddsALineWithANameTooLong()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(water.Id, wilma) with { Name = new string('a', 101) });

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AMemberAddsALineWithoutADirectionOrLineType()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage noDirection = await AddAsync(client, year, ValidLine(water.Id, wilma) with { Direction = null });
        using JsonDocument directionProblem = await ReadProblemAsync(noDirection);
        HttpResponseMessage noType = await AddAsync(client, year, ValidLine(water.Id, wilma) with { LineType = null });
        using JsonDocument typeProblem = await ReadProblemAsync(noType);

        ItShouldRefuseAMissingDirection();
        ItShouldRefuseAMissingLineType();

        void ItShouldRefuseAMissingDirection() => noDirection.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => directionProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidLineDirection"));

        void ItShouldRefuseAMissingLineType() => noType.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => typeProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidLineType"));
    }

    [Test]
    public async Task AMemberAddsALineWithADirectionThatIsNeitherIncomeNorExpense()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);
        string body = $$"""
            {
              "categoryId": "{{water.Id}}", "name": "Municipal", "direction": "sideways", "lineType": "fixed",
              "payers": [{ "userId": "{{wilma.Id.Value}}", "percent": 100 }], "beneficiary": { "household": true }
            }
            """;

        HttpResponseMessage response = await client.PostAsync(
            $"/api/budgets/{year}/lines", new StringContent(body, Encoding.UTF8, "application/json"), Cancellation);

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AMemberAddsALineToAYearThatHasNoBudget()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, UnusedYear(), ValidLine(Guid.NewGuid(), wilma));
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldFindNoBudget();

        void ItShouldFindNoBudget() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotFound"));
    }

    [Test]
    public async Task AMemberAddsALineWithoutABody()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, _) = await CreateBudgetWithCategoryAsync(client, "Water");

        HttpResponseMessage response = await client.PostAsync(
            $"/api/budgets/{year}/lines", new StringContent("", Encoding.UTF8, "application/json"), Cancellation);

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory on = fixture.CreateFactory(BudgetOn);
        using HttpClient onClient = await on.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(onClient, "Water");
        User wilma = await NewMemberAsync(on);
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient offClient = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await AddAsync(offClient, year, ValidLine(water.Id, wilma));

        ItShouldNotAddALine();
        await ItShouldAddNothing(on, year);

        void ItShouldNotAddALine() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInAddsALine()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/budgets/2027/lines", new AddLineRequest(Guid.NewGuid(), "Water", null, null, null, null), Cancellation);

        ItShouldTurnThemAway();

        void ItShouldTurnThemAway() => response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task AMemberAddsAnIncomeLineAsUtilityRecoveryForARentalUnit()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto recovery) = await CreateBudgetWithCategoryAsync(client, "Recovery");
        User wilma = await NewMemberAsync(factory);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(recovery.Id, wilma) with
        {
            Name = "Utility recovery",
            Direction = LineDirection.Income,
            RentalUnitId = unit.Id
        });
        LineDto? line = await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        List<Line> stored = await StoredLinesAsync(factory, year);

        ItShouldBeCreatedForTheUnit();
        ItShouldStoreTheUnit();

        void ItShouldBeCreatedForTheUnit() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            _ => line.ShouldNotBeNull().RentalUnitId.ShouldBe(unit.Id));

        void ItShouldStoreTheUnit() => stored.ShouldHaveSingleItem().RentalUnitId.ShouldBe(new RentalUnitId(unit.Id));
    }

    [Test]
    public async Task AMemberAddsAnExpenseLineForARentalUnit()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto water) = await CreateBudgetWithCategoryAsync(client, "Water");
        User wilma = await NewMemberAsync(factory);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(water.Id, wilma) with { RentalUnitId = unit.Id });
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldAddNothing(factory, year);

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.UtilityRecoveryNotIncome"));
    }

    [Test]
    public async Task AMemberAddsAnIncomeLineForARentalUnitThatDoesNotExist()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, CategoryDto recovery) = await CreateBudgetWithCategoryAsync(client, "Recovery");
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage response = await AddAsync(client, year, ValidLine(recovery.Id, wilma) with
        {
            Direction = LineDirection.Income,
            RentalUnitId = Guid.NewGuid()
        });
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldAddNothing(factory, year);

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("RentalUnit.NotFound"));
    }

    private static async Task<RentalUnitDto> AddUnitAsync(HttpClient client)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/rental-units", new CreateRentalUnitRequest($"Unit {Guid.NewGuid():N}"), Cancellation);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation))!;
    }

    private static AddLineRequest ValidLine(Guid categoryId, User payer) => new(
        categoryId,
        "Municipal water",
        LineDirection.Expense,
        LineType.Variable,
        [new PayerDto(payer.Id.Value, 100)],
        new BeneficiaryDto(Household: true));

    private static async Task<(int Year, CategoryDto Category)> CreateBudgetWithCategoryAsync(HttpClient client, string category)
    {
        int year = UnusedYear();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return (year, await AddCategoryAsync(client, year, new AddCategoryRequest(category)));
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, AddCategoryRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<BeneficiaryTagDto> CreateTagAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/beneficiary-tags", new BeneficiaryTagRequest($"Child {Guid.NewGuid():N}"), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<BeneficiaryTagDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int year, AddLineRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines", request, Cancellation);

    private static async Task<List<Line>> StoredLinesAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets
            .AsNoTracking()
            .SingleAsync(b => b.Year == year, Cancellation);
        return budget.Lines.ToList();
    }

    private static async Task ItShouldAddNothing(PostgresTestWebApplicationFactory factory, int year) =>
        (await StoredLinesAsync(factory, year)).ShouldBeEmpty();

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
}

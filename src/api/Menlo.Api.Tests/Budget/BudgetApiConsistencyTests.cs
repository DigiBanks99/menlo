using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// What the budget JSON endpoints share: every <c>Location</c> names a resource that can be read, a missing resource
/// answers a problem with a code, lists sort by name ignoring case, and names that must be unique are refused with 409
/// when they repeat. Against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetApiConsistencyTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static string Unique(string name) => $"{name} {Guid.NewGuid():N}";

    [Test]
    public async Task EveryLocationNamesAResourceThatCanBeRead()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);

        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        CategoryDto categoryBody = (await category.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage line = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                categoryBody.Id,
                "Water",
                LineDirection.Expense,
                LineType.Variable,
                [new PayerDto(wilma.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        HttpResponseMessage payslip = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payslips", new CreatePayslipRequest(wilma.Id.Value, "Main job"), Cancellation);
        HttpResponseMessage tag = await client.PostAsJsonAsync("/api/beneficiary-tags", new BeneficiaryTagRequest(Unique("Sam")), Cancellation);
        HttpResponseMessage unit = await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest(Unique("Flat")), Cancellation);

        HttpResponseMessage[] created = [category, line, payslip, tag, unit];
        List<(HttpResponseMessage Created, HttpResponseMessage Read, string CreatedBody, string ReadBody)> followed = [];
        foreach (HttpResponseMessage response in created)
        {
            HttpResponseMessage read = await client.GetAsync(response.Headers.Location, Cancellation);
            followed.Add((
                response,
                read,
                await response.Content.ReadAsStringAsync(Cancellation),
                await read.Content.ReadAsStringAsync(Cancellation)));
        }

        ItShouldHaveCreatedEach();
        ItShouldAnswerEachLocationWithTheBodyOfTheCreate();

        void ItShouldHaveCreatedEach() => followed.ShouldAllBe(f => f.Created.StatusCode == HttpStatusCode.Created);

        void ItShouldAnswerEachLocationWithTheBodyOfTheCreate() => followed.ShouldAllBe(f =>
            f.Read.StatusCode == HttpStatusCode.OK && JsonEquals(f.CreatedBody, f.ReadBody));
    }

    [Test]
    public async Task AMemberReadsACategoryWithItsSubcategories()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto top = await AddCategoryAsync(client, year, new AddCategoryRequest("Home"));
        CategoryDto zed = await AddCategoryAsync(client, year, new AddCategoryRequest("Zed", top.Id));
        CategoryDto apple = await AddCategoryAsync(client, year, new AddCategoryRequest("apple", top.Id));

        CategoryDto? read = await client.GetFromJsonAsync<CategoryDto>($"/api/budgets/{year}/categories/{top.Id}", Json, Cancellation);

        ItShouldListTheSubcategoriesByNameIgnoringCase();

        void ItShouldListTheSubcategoriesByNameIgnoringCase() => read.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.Name.ShouldBe("Home"),
            c => c.Children.Select(child => child.Id).ShouldBe([apple.Id, zed.Id]));
    }

    [Test]
    public async Task AMemberReadsSomethingThatIsNotThere()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        int noYear = TestYears.Next();
        Guid missing = Guid.NewGuid();

        (string Url, string Code)[] expected =
        [
            ($"/api/budgets/{noYear}", "Budget.NotFound"),
            ($"/api/budgets/{noYear}/plan", "Budget.NotFound"),
            ($"/api/budgets/{year}/categories/{missing}", "Budget.CategoryNotFound"),
            ($"/api/budgets/{noYear}/categories/{missing}", "Budget.NotFound"),
            ($"/api/budgets/{year}/lines/{missing}", "Budget.LineNotFound"),
            ($"/api/budgets/{year}/payslips/{missing}", "Budget.PayslipNotFound"),
            ($"/api/budgets/{noYear}/payslips/{missing}", "Budget.NotFound"),
            ($"/api/beneficiary-tags/{missing}", "Budget.BeneficiaryTagNotFound"),
            ($"/api/rental-units/{missing}", "RentalUnit.NotFound")
        ];
        List<(string Url, string Expected, HttpStatusCode Status, string? Code)> answers = [];
        foreach ((string url, string code) in expected)
        {
            HttpResponseMessage response = await client.GetAsync(url, Cancellation);
            using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            answers.Add((url, code, response.StatusCode, problem.RootElement.GetProperty("code").GetString()));
        }

        ItShouldAnswerEachWithAProblemAndItsCode();

        void ItShouldAnswerEachWithAProblemAndItsCode() => answers.ShouldAllBe(a =>
            a.Status == HttpStatusCode.NotFound && a.Code == a.Expected);
    }

    [Test]
    public async Task TheBudgetIsSwitchedOffForTheReadRoutes()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid id = Guid.NewGuid();

        List<HttpStatusCode> statuses = [];
        foreach (string url in new[]
        {
            $"/api/budgets/2030/categories/{id}",
            $"/api/budgets/2030/lines/{id}",
            $"/api/budgets/2030/payslips/{id}",
            $"/api/beneficiary-tags/{id}"
        })
        {
            statuses.Add((await client.GetAsync(url, Cancellation)).StatusCode);
        }

        ItShouldAnswerNotFoundEverywhere();

        void ItShouldAnswerNotFoundEverywhere() => statuses.ShouldAllBe(status => status == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task RentalUnitsAreListedByNameIgnoringCase()
    {
        string prefix = Unique("Sort");
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        foreach (string name in new[] { $"{prefix} Zed", $"{prefix} apple", $"{prefix} Mango" })
        {
            (await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest(name), Cancellation)).EnsureSuccessStatusCode();
        }

        List<RentalUnitDto>? units = await client.GetFromJsonAsync<List<RentalUnitDto>>("/api/rental-units", Json, Cancellation);

        ItShouldSortLikeTheOtherLists();

        void ItShouldSortLikeTheOtherLists() => units.ShouldNotBeNull()
            .Where(u => u.Name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(u => u.Name)
            .ShouldBe([$"{prefix} apple", $"{prefix} Mango", $"{prefix} Zed"]);
    }

    [Test]
    public async Task AMemberAddsARentalUnitWhoseNameIsTaken()
    {
        string name = Unique("Garden flat");
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await AddUnitAsync(client, name);

        HttpResponseMessage repeated = await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest($"  {name.ToUpperInvariant()} "), Cancellation);
        using JsonDocument problem = JsonDocument.Parse(await repeated.Content.ReadAsStringAsync(Cancellation));
        List<RentalUnitDto>? units = await client.GetFromJsonAsync<List<RentalUnitDto>>("/api/rental-units", Json, Cancellation);

        ItShouldBeRefusedAsAConflict();
        ItShouldKeepOneUnit();

        void ItShouldBeRefusedAsAConflict() => repeated.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("RentalUnit.NameTaken"));

        void ItShouldKeepOneUnit() => units.ShouldNotBeNull()
            .Count(u => string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase)).ShouldBe(1);
    }

    [Test]
    public async Task AMemberRenamesARentalUnit()
    {
        string name = Unique("Cottage");
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        RentalUnitDto taken = await AddUnitAsync(client, name);
        RentalUnitDto other = await AddUnitAsync(client, Unique("Loft"));

        HttpResponseMessage toTaken = await client.PatchAsJsonAsync($"/api/rental-units/{other.Id}", new UpdateRentalUnitRequest(name.ToLowerInvariant()), Cancellation);
        using JsonDocument problem = JsonDocument.Parse(await toTaken.Content.ReadAsStringAsync(Cancellation));
        HttpResponseMessage toItsOwnInAnotherCase = await client.PatchAsJsonAsync($"/api/rental-units/{taken.Id}", new UpdateRentalUnitRequest(name.ToUpperInvariant()), Cancellation);
        RentalUnitDto? stored = await client.GetFromJsonAsync<RentalUnitDto>($"/api/rental-units/{other.Id}", Json, Cancellation);

        ItShouldRefuseAnotherUnitsName();
        ItShouldAllowItsOwnNameInAnotherCase();
        ItShouldKeepTheOtherUnitsName();

        void ItShouldRefuseAnotherUnitsName() => toTaken.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("RentalUnit.NameTaken"));

        void ItShouldAllowItsOwnNameInAnotherCase() => toItsOwnInAnotherCase.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldKeepTheOtherUnitsName() => stored.ShouldBe(other);
    }

    [Test]
    public async Task AMemberAddsAPayslipWhoseNameTheOwnerAlreadyHas()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        User pieter = await NewMemberAsync(factory);
        (await AddPayslipAsync(client, year, wilma, "Main job")).EnsureSuccessStatusCode();

        HttpResponseMessage repeated = await AddPayslipAsync(client, year, wilma, "  MAIN JOB ");
        using JsonDocument problem = JsonDocument.Parse(await repeated.Content.ReadAsStringAsync(Cancellation));
        HttpResponseMessage otherOwner = await AddPayslipAsync(client, year, pieter, "Main job");
        HttpResponseMessage nextYear = await AddPayslipAsync(client, await CreateBudgetAsync(client), wilma, "Main job");

        ItShouldBeRefusedAsAConflict();
        ItShouldLetAnotherOwnerUseTheName();
        ItShouldLetTheSameOwnerUseTheNameInAnotherBudget();

        void ItShouldBeRefusedAsAConflict() => repeated.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipNameTaken"));

        void ItShouldLetAnotherOwnerUseTheName() => otherOwner.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldLetTheSameOwnerUseTheNameInAnotherBudget() => nextYear.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Test]
    public async Task AMemberRenamesAPayslipToAnotherOfTheOwnersNames()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        User wilma = await NewMemberAsync(factory);
        User pieter = await NewMemberAsync(factory);
        (await AddPayslipAsync(client, year, wilma, "Main job")).EnsureSuccessStatusCode();
        PayslipDto side = (await (await AddPayslipAsync(client, year, wilma, "Side job")).Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation)).ShouldNotBeNull();
        PayslipDto others = (await (await AddPayslipAsync(client, year, pieter, "Day job")).Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation)).ShouldNotBeNull();

        HttpResponseMessage toTaken = await client.PatchAsJsonAsync($"/api/budgets/{year}/payslips/{side.Id}", new UpdatePayslipRequest("main job"), Cancellation);
        using JsonDocument problem = JsonDocument.Parse(await toTaken.Content.ReadAsStringAsync(Cancellation));
        HttpResponseMessage toAnotherOwnersName = await client.PatchAsJsonAsync($"/api/budgets/{year}/payslips/{side.Id}", new UpdatePayslipRequest("Day job"), Cancellation);
        HttpResponseMessage toItsOwnInAnotherCase = await client.PatchAsJsonAsync($"/api/budgets/{year}/payslips/{others.Id}", new UpdatePayslipRequest("DAY JOB"), Cancellation);

        ItShouldRefuseAnotherPayslipOfTheOwner();
        ItShouldAllowAnotherOwnersName();
        ItShouldAllowItsOwnNameInAnotherCase();

        void ItShouldRefuseAnotherPayslipOfTheOwner() => toTaken.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.PayslipNameTaken"));

        void ItShouldAllowAnotherOwnersName() => toAnotherOwnersName.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldAllowItsOwnNameInAnotherCase() => toItsOwnInAnotherCase.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static bool JsonEquals(string left, string right) =>
        JsonSerializer.Serialize(JsonDocument.Parse(left).RootElement) == JsonSerializer.Serialize(JsonDocument.Parse(right).RootElement);

    private static async Task<int> CreateBudgetAsync(HttpClient client)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return year;
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, AddCategoryRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<RentalUnitDto> AddUnitAsync(HttpClient client, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest(name), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> AddPayslipAsync(HttpClient client, int year, User owner, string name) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/payslips", new CreatePayslipRequest(owner.Id.Value, name), Cancellation);

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");
}

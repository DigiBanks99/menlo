using Menlo.Api.Budget;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// A budget for a home loan in January of its year, with an interest rate of 10.50%. The rate is a global variable, so
/// tests that use it run one at a time: mark them <c>[NotInParallel(GlobalVariablesInTests.Key)]</c>.
/// </summary>
internal static class HomeLoanInTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    /// <summary>15 January of a year.</summary>
    public static DateTimeOffset January(int year) => new(year, 1, 15, 10, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Creates the year's budget with a category, House, and in it the lines Bond, R9 500.00 a month, and Rates.
    /// </summary>
    public static async Task<HomeLoanBudget> CreateAsync(IServiceProvider services, int year)
    {
        await GlobalVariablesInTests.ClearAsync(services);
        await GlobalVariablesInTests.AddInterestAsync(services, 10.5m, new DateOnly(year - 1, 6, 1));
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Home Loan Member");

        using IServiceScope scope = services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<BudgetHandlers>().CreateAsync(year, Cancellation)).IsSuccess.ShouldBeTrue();
        CategoryDto house = (await scope.ServiceProvider.GetRequiredService<BudgetHandlers>()
            .AddCategoryAsync(year, "House", null, Cancellation)).Value;
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        LineDto bond = await AddAsync("Bond");
        LineDto rates = await AddAsync("Rates");
        (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>()
            .CommitAsync(year, new CommitRequest(1, [new LineAmountDto(bond.Id, 9_500m), new LineAmountDto(rates.Id, 1_200m)]), Cancellation)).IsSuccess.ShouldBeTrue();

        return new HomeLoanBudget(year, member.Id.Value, house.Id, bond.Id, rates.Id);

        async Task<LineDto> AddAsync(string name) => (await lines.AddLineAsync(
            year,
            new AddLineRequest(house.Id, name, LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation)).Value;
    }

    /// <summary>
    /// The setup form filled in: R1 000 000.00 owed at the end of last December, 240 months left, a new line for the
    /// interest, the capital, the insurance on the house (R1 000.00) and the bank's fee (R69.00), and no other.
    /// </summary>
    public static Dictionary<string, string> Form(HomeLoanBudget budget) => new()
    {
        ["owed"] = "1 000 000",
        ["owedAtEndOf"] = $"{budget.Year - 1}-12",
        ["monthsLeft"] = "240",
        ["interest"] = "new",
        ["capital"] = "new",
        ["extraPayments"] = "",
        ["homeownersInsurance"] = "new",
        ["homeownersInsuranceAmount"] = "1 000",
        ["bondInsurance"] = "",
        ["monthlyFee"] = "new",
        ["monthlyFeeAmount"] = "69",
        ["payerId"] = budget.Member.ToString(),
        ["payerPercent"] = "100"
    };

    /// <summary>The year's plan.</summary>
    public static async Task<PlanDto> PlanAsync(this HttpClient client, int year) =>
        (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Json, Cancellation)).ShouldNotBeNull();
}

/// <summary>The budget a home loan is set up in.</summary>
internal sealed record HomeLoanBudget(int Year, Guid Member, Guid House, Guid Bond, Guid Rates)
{
    /// <summary>The address of its home loan.</summary>
    public string Url => $"/budgets/{Year}/home-loan";
}

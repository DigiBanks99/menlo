using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Microsoft.Extensions.DependencyInjection;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// Sets up a month for the tests of Home, through the handlers behind the API: a budget whose lines plan the same amount
/// from the month on, and payments in it. Two members share every expense, and Anna gets the income.
/// </summary>
internal sealed class HomeMonth
{
    private readonly IServiceProvider _services;
    private readonly int _year;
    private readonly int _month;
    private readonly User _anna;
    private readonly User _ben;
    private readonly Dictionary<string, Guid> _categories = [];
    private readonly Dictionary<string, Guid> _lines = [];

    private HomeMonth(IServiceProvider services, int year, int month, User anna, User ben)
    {
        _services = services;
        _year = year;
        _month = month;
        _anna = anna;
        _ben = ben;
    }

    public Guid Anna => _anna.Id.Value;

    public Guid Ben => _ben.Id.Value;

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    public static async Task<HomeMonth> CreateAsync(IServiceProvider services, int year, int month)
    {
        async Task<User> Member(string name) => await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: name);

        HomeMonth created = new(services, year, month, await Member("Anna"), await Member("Ben"));
        await created.WithAsync<BudgetHandlers>(async budgets => (await budgets.CreateAsync(year, Cancellation)).IsSuccess);
        return created;
    }

    public async Task PlanAsync(string category, string line, LineDirection direction, decimal amount)
    {
        if (!_categories.ContainsKey(category))
        {
            await WithAsync<BudgetHandlers>(async budgets =>
            {
                Result<CategoryDto, BudgetError> added = await budgets.AddCategoryAsync(_year, category, null, Cancellation);
                _categories[category] = added.Value.Id;
                return added.IsSuccess;
            });
        }

        List<PayerDto> payers = direction == LineDirection.Expense
            ? [new PayerDto(_anna.Id.Value, 50), new PayerDto(_ben.Id.Value, 50)]
            : [new PayerDto(_anna.Id.Value, 100)];
        await WithAsync<BudgetLineHandlers>(async lines =>
        {
            Result<LineDto, BudgetError> added = await lines.AddLineAsync(
                _year,
                new AddLineRequest(_categories[category], line, direction, LineType.Variable, payers, new BeneficiaryDto(Household: true)),
                Cancellation);
            _lines[line] = added.Value.Id;
            return added.IsSuccess;
        });
        await WithAsync<BudgetPlanHandlers>(async plan =>
            (await plan.CommitAsync(_year, new CommitRequest(_month, [new LineAmountDto(_lines[line], amount)]), Cancellation)).IsSuccess);
    }

    // Anna pays, unless a test says who does
    public Task PayAsync(string line, decimal amount, Guid? by = null) => RecordAsync(new PaymentSplitRequest(_lines[line], null, amount), by ?? Anna);

    public Task PayUnsortedAsync(string category, decimal amount) => RecordAsync(new PaymentSplitRequest(null, _categories[category], amount), Anna);

    private Task RecordAsync(PaymentSplitRequest split, Guid by) => WithAsync<PaymentHandlers>(async payments =>
        (await payments.RecordAsync(
            _year,
            new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(_year, _month, 3), split.Amount, by, null, [split]),
            Cancellation)).IsSuccess);

    private async Task WithAsync<THandler>(Func<THandler, Task<bool>> act)
        where THandler : notnull
    {
        using IServiceScope scope = _services.CreateScope();
        (await act(scope.ServiceProvider.GetRequiredService<THandler>())).ShouldBeTrue();
    }
}

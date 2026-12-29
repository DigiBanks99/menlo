using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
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

    /// <summary>
    /// The agent's suggestion on a line, made a minute after the last one. A line has one open suggestion for each trigger.
    /// </summary>
    public async Task<Guid> SuggestAsync(string line, string name, SuggestionTrigger trigger = SuggestionTrigger.VariableOverTrend)
    {
        Clock.Now += TimeSpan.FromMinutes(1);
        Guid id = Guid.Empty;
        await WithAsync<BudgetProposalHandlers>(async proposals =>
        {
            Result<SuggestionResultDto, BudgetError> made = await proposals.SuggestAsync(
                _year,
                new SuggestRequest(_lines[line], trigger, VarianceBand.Worse, name, $"{line} costs more than planned."),
                Cancellation);
            id = made.Value.Proposal!.Id;
            return made.IsSuccess;
        });
        return id;
    }

    /// <summary>A trigger, added on the 1st of the month it is expected in: one can't be added after its month.</summary>
    public async Task<Guid> ExpectAsync(string trigger, int month)
    {
        DateTimeOffset now = Clock.Now;
        Clock.Now = new DateTimeOffset(_year, month, 1, 10, 0, 0, TimeSpan.Zero);
        Guid id = Guid.Empty;
        await WithAsync<BudgetTriggerHandlers>(async triggers =>
        {
            Result<TriggerDto, BudgetError> added = await triggers.AddAsync(_year, new AddTriggerRequest(trigger, month), Cancellation);
            id = added.Value.Id;
            return added.IsSuccess;
        });
        Clock.Now = now;
        return id;
    }

    /// <summary>The host's clock.</summary>
    public FixedTimeProvider Clock => (FixedTimeProvider)_services.GetRequiredService<TimeProvider>();

    /// <summary>The ID of a planned line.</summary>
    public Guid LineOf(string name) => _lines[name];

    /// <summary>The ID of a category with a planned line.</summary>
    public Guid CategoryOf(string name) => _categories[name];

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

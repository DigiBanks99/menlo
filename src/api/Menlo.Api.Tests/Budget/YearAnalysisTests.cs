using CSharpFunctionalExtensions;
using Menlo.AI.Analysis;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// Pass 2 against a real PostgreSQL database: the model is asked once over the plan and the findings, through a fake
/// chat client, and a model that fails leaves no analysis.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class YearAnalysisTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task OneModelCallOverThePlanAndTheFindingsGivesTheAnalysis()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        FakeChat chat = new(line => $$"""
            {"negativeNets":[{"net":"N1","month":3,"reason":"Food outruns the plan."}],
             "causes":[{"line":"{{line}}","reason":"Food is over."}],
             "roomToCut":[{"line":"{{line}}","reason":"Food can come down."}]}
            """);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero), services => Use(services, chat));
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        using IServiceScope scope = may.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<YearAnalysisHandlers>().AnalyseAsync(year, Cancellation);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldSatisfyAllConditions(
            a => a.NegativeNets.Select(n => n.Month).ShouldBe([3]),
            a => a.NegativeNets[0].Net.ShouldNotBeNullOrWhiteSpace(),
            a => a.Causes.Select(c => c.LineId.Value).ShouldBe([food.Id]),
            a => a.RoomToCut.Select(c => c.LineId.Value).ShouldBe([food.Id]));
        chat.Calls.ShouldBe(1);
        chat.Prompt.ShouldSatisfyAllConditions(
            p => p.ShouldContain("Food (expense, variable, CAN BE CUT): 2500"),
            p => p.ShouldContain("Follow Member:"),
            p => p.ShouldContain(": Household:"),
            p => p.ShouldContain("What the rules found:"),
            p => p.ShouldContain("Food came to"));
    }

    [Test]
    public async Task AModelThatIsDownGivesNoAnalysis()
    {
        int year = TestYears.Next();
        await SetUpAsync(year);
        FakeChat chat = new(_ => throw new HttpRequestException("refused"));
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero), services => Use(services, chat));

        using IServiceScope scope = may.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<YearAnalysisHandlers>().AnalyseAsync(year, Cancellation);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeOfType<ModelPassError>().Failure.ShouldBe(ModelPassFailure.Unavailable);
    }

    [Test]
    public async Task AnInvalidAnswerGivesNoAnalysis()
    {
        int year = TestYears.Next();
        await SetUpAsync(year);
        FakeChat chat = new(_ => "I think food is too high.");
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero), services => Use(services, chat));

        using IServiceScope scope = may.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<YearAnalysisHandlers>().AnalyseAsync(year, Cancellation);

        result.Error.ShouldBeOfType<ModelPassError>().Failure.ShouldBe(ModelPassFailure.Invalid);
    }

    [Test]
    public async Task AYearWithNoBudgetIsNotAnalysed()
    {
        FakeChat chat = new(_ => "{}");
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(2026, 5, 10, 10, 0, 0, TimeSpan.Zero), services => Use(services, chat));

        using IServiceScope scope = may.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<YearAnalysisHandlers>().AnalyseAsync(1999, Cancellation);

        result.Error.ShouldBeOfType<BudgetNotFoundError>();
        chat.Calls.ShouldBe(0);
    }

    private static void Use(IServiceCollection services, FakeChat chat)
    {
        services.RemoveAll<IChatClient>();
        services.AddSingleton<IChatClient>(chat);
    }

    // Answers with what the script makes of the line key of the one line that can be cut (L1: it is the only line)
    private sealed class FakeChat(Func<string, string> script) : IChatClient
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public string Prompt { get; private set; } = string.Empty;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            Prompt = string.Concat(messages.Select(m => m.Text));

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, script("L1"))));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    // A Food line planning R2 500 a month from January, set up in January so the plan can be committed from month 1
    private async Task<(LineDto Line, User Member)> SetUpAsync(int year)
    {
        await using PostgresTestWebApplicationFactory january = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await january.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await UserApiTestData.ProvisionUserAsync(
            january.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Follow Member");
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                home.Id,
                "Food",
                LineDirection.Expense,
                LineType.Variable,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true),
                CanBeCut: true),
            Cancellation);
        response.EnsureSuccessStatusCode();
        LineDto line = (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(1, [new LineAmountDto(line.Id, 2500m)]),
            Cancellation)).EnsureSuccessStatusCode();

        return (line, member);
    }

    private static Task PayAsync(
        PostgresTestWebApplicationFactory factory, int year, Guid lineId, User member, params object[] monthsAndAmounts) =>
        PayAsync(factory, year, lineId, member, PaymentKind.ExpensePayment, monthsAndAmounts);

    private static async Task PayAsync(
        PostgresTestWebApplicationFactory factory, int year, Guid lineId, User member, PaymentKind kind, params object[] monthsAndAmounts)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        for (int i = 0; i < monthsAndAmounts.Length; i += 2)
        {
            Money amount = Money.Create((decimal)monthsAndAmounts[i + 1], "ZAR").Value;
            context.Payments.Add(Payment.Record(budget, new NewPayment(
                kind,
                new DateOnly(year, (int)monthsAndAmounts[i], 14),
                amount,
                member.Id,
                null,
                [new NewPaymentSplit(new LineId(lineId), null, amount)])).Value);
        }

        await context.SaveChangesAsync(Cancellation);
    }
}

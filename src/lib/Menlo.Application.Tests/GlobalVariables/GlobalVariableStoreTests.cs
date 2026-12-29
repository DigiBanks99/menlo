using CSharpFunctionalExtensions;
using Menlo.Application.Common;
using Menlo.Application.GlobalVariables;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Entities;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Menlo.Application.Tests.GlobalVariables;

[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class GlobalVariableStoreTests(PersistenceFixture fixture)
{
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static InterestRate Interest(decimal percent) => InterestRate.Create(percent).Value;

    private static InflationRate Inflation(decimal percent) => InflationRate.Create(percent).Value;

    [Before(Test)]
    public Task StartWithNoValues() =>
        WithAsync<MenloDbContext, int>(context => context.GlobalVariableValues.ExecuteDeleteAsync(Cancellation));

    [After(Test)]
    public void PutTheClockBack() => fixture.Clock.AdjustTime(TestClock.Start);

    [Test]
    [Arguments("2027-01-01", 10.50, "2027-01-01")]
    [Arguments("2027-03-15", 10.50, "2027-01-01")]
    [Arguments("2027-05-31", 10.50, "2027-01-01")]
    [Arguments("2027-06-01", 10.25, "2027-06-01")]
    [Arguments("2027-08-15", 10.25, "2027-06-01")]
    public async Task AValueCountsFromItsDateUntilTheNextOneStarts(string on, decimal percent, string countsFrom)
    {
        await AddAsync(Interest(10.25m), June);
        await AddAsync(Interest(10.50m), January);

        (await GetAsync<InterestRate>(DateOnly.Parse(on))).ShouldBe(new Dated<InterestRate>(Interest(percent), DateOnly.Parse(countsFrom)));
    }

    [Test]
    public async Task WithoutADateItIsTodayInSouthAfrica()
    {
        await AddAsync(Interest(10.50m), January);
        await AddAsync(Interest(10.25m), June);

        // One minute before midnight on 31 May in South Africa, then midnight: still 31 May in UTC
        fixture.Clock.AdjustTime(new DateTimeOffset(2027, 5, 31, 21, 59, 0, TimeSpan.Zero));
        (await GetAsync<InterestRate>())!.CountsFrom.ShouldBe(January);

        fixture.Clock.AdjustTime(new DateTimeOffset(2027, 5, 31, 22, 0, 0, TimeSpan.Zero));
        (await GetAsync<InterestRate>())!.CountsFrom.ShouldBe(June);
    }

    [Test]
    public async Task ThereIsNoValueBeforeTheFirstOne()
    {
        (await GetAsync<InterestRate>(June)).ShouldBeNull();

        await AddAsync(Interest(10.50m), January);

        (await GetAsync<InterestRate>(January.AddDays(-1))).ShouldBeNull();
    }

    [Test]
    public async Task OneVariablesValuesDontShowUpForTheOther()
    {
        await AddAsync(Interest(10.50m), January);
        (await GetAsync<InflationRate>(June)).ShouldBeNull();

        await AddAsync(Inflation(-0.5m), January);

        (await GetAsync<InterestRate>(June))!.Value.ShouldBe(Interest(10.50m));
        (await GetAsync<InflationRate>(June))!.Value.ShouldBe(Inflation(-0.5m));
    }

    [Test]
    public async Task AValueIsStoredAsItsKindAndItsJsonWithWhoAddedIt()
    {
        GlobalVariableValueId id = (await AddAsync(Interest(10.25m), June)).Value;

        string stored = await WithAsync<MenloDbContext, string>(context => context.Database
            .SqlQuery<string>($"""SELECT kind || ' ' || value::text AS "Value" FROM shared.global_variable_values WHERE id = {id.Value}""")
            .SingleAsync(Cancellation));
        GlobalVariableValue value = await WithAsync<IGlobalVariableContext, GlobalVariableValue>(context =>
            context.GlobalVariableValues.AsNoTracking().SingleAsync(v => v.Id == id, Cancellation));

        stored.ShouldBe("""InterestRate {"percent": 10.25}""");
        value.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId);
        value.CreatedAt.ShouldBe(fixture.Clock.GetUtcNow());
    }

    [Test]
    public async Task ASecondValueForTheSameDateIsRefused()
    {
        await AddAsync(Interest(10.50m), January);

        Result<GlobalVariableValueId, GlobalVariableError> second = await AddAsync(Interest(9m), January);

        ItShouldSayThatTheDateIsTaken(second);
        (await GetAsync<InterestRate>(January))!.Value.ShouldBe(Interest(10.50m));
    }

    [Test]
    public async Task AValueSomeoneElseSavesForTheSameDateAtTheSameTimeIsRefused()
    {
        // Another person's value is saved but not yet committed, so the check doesn't see it and the save has to wait for it
        await using NpgsqlConnection other = new(fixture.Services.GetRequiredService<IConfiguration>().GetConnectionString("menlo"));
        await other.OpenAsync(Cancellation);
        await using NpgsqlTransaction transaction = await other.BeginTransactionAsync(Cancellation);
        await using NpgsqlCommand insert = new(
            """INSERT INTO shared.global_variable_values (id, kind, counts_from, value) VALUES (gen_random_uuid(), 'InterestRate', '2027-01-01', '{"percent": 10.5}')""",
            other,
            transaction);
        await insert.ExecuteNonQueryAsync(Cancellation);

        Task<Result<GlobalVariableValueId, GlobalVariableError>> second = AddAsync(Interest(9m), January);
        await UntilASaveWaitsAsync();
        await transaction.CommitAsync(Cancellation);

        ItShouldSayThatTheDateIsTaken(await second);
        (await GetAsync<InterestRate>(January))!.Value.ShouldBe(Interest(10.50m));
    }

    private static void ItShouldSayThatTheDateIsTaken(Result<GlobalVariableValueId, GlobalVariableError> added)
    {
        DateTakenError error = added.Error.ShouldBeOfType<DateTakenError>();
        error.Kind.ShouldBe(GlobalVariableKind.InterestRate);
        error.CountsFrom.ShouldBe(January);
        error.Message.ShouldBe("There is already a value from 1 January 2027. Choose another date.");
    }

    private async Task UntilASaveWaitsAsync()
    {
        while (await WithAsync<MenloDbContext, int>(context => context.Database
                   .SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM pg_locks WHERE NOT granted""")
                   .SingleAsync(Cancellation)) == 0)
        {
            await Task.Delay(20, Cancellation);
        }
    }

    private Task<Result<GlobalVariableValueId, GlobalVariableError>> AddAsync(GlobalVariable value, DateOnly countsFrom) =>
        WithAsync<IGlobalVariables, Result<GlobalVariableValueId, GlobalVariableError>>(variables => variables.AddAsync(value, countsFrom, Cancellation));

    private Task<Dated<T>?> GetAsync<T>(DateOnly? on = null) where T : IGlobalVariable =>
        WithAsync<IGlobalVariables, Dated<T>?>(variables => variables.GetAsync<T>(on, Cancellation));

    private async Task<TResult> WithAsync<TService, TResult>(Func<TService, Task<TResult>> act) where TService : notnull
    {
        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }
}

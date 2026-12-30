using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Common;
using Menlo.Application.GlobalVariables;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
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
        GlobalVariableValueId id = (await AddAsync(Interest(10.25m), June)).Value.Id;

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

        Result<GlobalVariableSaved, GlobalVariableError> second = await AddAsync(Interest(9m), January);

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

        Task<Result<GlobalVariableSaved, GlobalVariableError>> second = AddAsync(Interest(9m), January);
        await UntilASaveWaitsAsync();
        await transaction.CommitAsync(Cancellation);

        ItShouldSayThatTheDateIsTaken(await second);
        (await GetAsync<InterestRate>(January))!.Value.ShouldBe(Interest(10.50m));
    }

    [Test]
    public async Task TheHistoryHasEveryValueOfTheVariableTheLatestDateFirst()
    {
        GlobalVariableValueId january = (await AddAsync(Interest(10.50m), January)).Value.Id;
        GlobalVariableValueId june = (await AddAsync(Interest(10.25m), June)).Value.Id;
        await AddAsync(Inflation(4m), January);

        IReadOnlyList<GlobalVariableEntry> history = await HistoryAsync();

        history.Select(entry => (entry.Id, entry.Value.Value, entry.CountsFrom))
            .ShouldBe([(june, Interest(10.25m), June), (january, Interest(10.50m), January)]);
        history.ShouldAllBe(entry => entry.ChangedBy == TestAuditStampFactory.TestUserId && entry.ChangedAt == fixture.Clock.GetUtcNow());
    }

    [Test]
    public async Task ACorrectionTakesThePlaceOfTheValueAlsoForAPastDate()
    {
        await AddAsync(Interest(10.50m), January);
        await AddAsync(Interest(10.25m), June);
        GlobalVariableEntry january = (await HistoryAsync())[1];
        fixture.Clock.Advance(TimeSpan.FromDays(1));

        (await CorrectAsync(january, Interest(11m), January)).IsSuccess.ShouldBeTrue();

        (await GetAsync<InterestRate>(new DateOnly(2027, 3, 15)))!.Value.ShouldBe(Interest(11m));
        GlobalVariableEntry corrected = (await HistoryAsync())[1];
        corrected.Id.ShouldBe(january.Id);
        corrected.Version.ShouldNotBe(january.Version);
        corrected.ChangedAt.ShouldBe(fixture.Clock.GetUtcNow());
    }

    [Test]
    public async Task SavingAValueAsItWasIsNoChange()
    {
        await AddAsync(Interest(10.50m), January);
        GlobalVariableEntry before = (await HistoryAsync())[0];
        fixture.Clock.Advance(TimeSpan.FromDays(1));

        (await CorrectAsync(before, Interest(10.50m), January)).IsSuccess.ShouldBeTrue();

        (await HistoryAsync())[0].ShouldBe(before);
    }

    [Test]
    public async Task AValueMovesToAFreeDateButNotToATakenOne()
    {
        await AddAsync(Interest(10.50m), January);
        await AddAsync(Interest(10.25m), June);

        Result<GlobalVariableSaved, GlobalVariableError> taken = await CorrectAsync((await HistoryAsync())[0], Interest(10.25m), January);
        Result<GlobalVariableSaved, GlobalVariableError> free = await CorrectAsync((await HistoryAsync())[0], Interest(10.25m), June.AddMonths(1));

        taken.Error.ShouldBeOfType<DateTakenError>().Message.ShouldBe("There is already a value from 1 January 2027. Choose another date.");
        free.IsSuccess.ShouldBeTrue();
        (await GetAsync<InterestRate>(June))!.Value.ShouldBe(Interest(10.50m));
        (await GetAsync<InterestRate>(June.AddMonths(1)))!.Value.ShouldBe(Interest(10.25m));
    }

    [Test]
    public async Task AfterARemovalTheValueBeforeItCountsAgain()
    {
        await AddAsync(Interest(10.50m), January);
        await AddAsync(Interest(10.25m), June);

        (await RemoveAsync((await HistoryAsync())[0])).IsSuccess.ShouldBeTrue();
        (await GetAsync<InterestRate>(June))!.Value.ShouldBe(Interest(10.50m));

        (await RemoveAsync((await HistoryAsync())[0])).IsSuccess.ShouldBeTrue();
        (await GetAsync<InterestRate>(June)).ShouldBeNull();
        (await WithAsync<MenloDbContext, int>(context => context.GlobalVariableValues.CountAsync(Cancellation))).ShouldBe(0);
    }

    [Test]
    public async Task AChangeToAnOldVersionChangesNothing()
    {
        await AddAsync(Interest(10.50m), January);
        GlobalVariableEntry read = (await HistoryAsync())[0];
        await CorrectAsync(read, Interest(11m), January);

        (await CorrectAsync(read, Interest(12m), January)).Error.ShouldBeOfType<ValueChangedError>();
        (await RemoveAsync(read)).Error.ShouldBeOfType<ValueChangedError>();

        (await GetAsync<InterestRate>(January))!.Value.ShouldBe(Interest(11m));
    }

    [Test]
    public async Task AValueThatIsGoneIsntFound()
    {
        await AddAsync(Interest(10.50m), January);
        GlobalVariableEntry read = (await HistoryAsync())[0];
        await RemoveAsync(read);

        (await CorrectAsync(read, Interest(12m), January)).Error.ShouldBeOfType<ValueNotFoundError>();
        (await RemoveAsync(read)).Error.ShouldBeOfType<ValueNotFoundError>().Id.ShouldBe(read.Id);
    }

    [Test]
    [Arguments("UPDATE shared.global_variable_values SET value = '{\"percent\": 9}'", typeof(ValueChangedError))]
    [Arguments("DELETE FROM shared.global_variable_values", typeof(ValueNotFoundError))]
    public async Task AChangeSomeoneElseMakesAtTheSameTimeWins(string change, Type error)
    {
        await AddAsync(Interest(10.50m), January);
        GlobalVariableEntry read = (await HistoryAsync())[0];

        // The other change isn't committed yet, so the version still matches and the save has to wait for it
        await using NpgsqlConnection other = new(fixture.Services.GetRequiredService<IConfiguration>().GetConnectionString("menlo"));
        await other.OpenAsync(Cancellation);
        await using NpgsqlTransaction transaction = await other.BeginTransactionAsync(Cancellation);
        await using NpgsqlCommand command = new(change, other, transaction);
        await command.ExecuteNonQueryAsync(Cancellation);

        Task<Result<GlobalVariableSaved, GlobalVariableError>> mine = CorrectAsync(read, Interest(12m), January);
        await UntilASaveWaitsAsync();
        await transaction.CommitAsync(Cancellation);

        (await mine).Error.ShouldBeOfType(error);
    }

    [Test]
    public async Task ASalaryIncreaseKeepsEveryMembersMonthsAndPercentages()
    {
        UserId anna = await SaveMemberAsync();
        UserId ben = await SaveMemberAsync();
        SalaryIncrease first = Salary((anna, 1, 5m), (anna, 7, 6.25m), (ben, 3, 4m));
        await AddAsync(first, January);
        await AddAsync(Salary((anna, 1, 3m), (ben, 3, -2m)), January.AddYears(1));
        await AddAsync(Interest(10.50m), January);

        (await GetAsync<SalaryIncrease>(June)).ShouldBe(new Dated<SalaryIncrease>(first, January));
        (await GetAsync<SalaryIncrease>(June.AddYears(1)))!.Value.For(ben, 3).ShouldBe(-2m);
        (await GetAsync<SalaryIncrease>(January.AddDays(-1))).ShouldBeNull();
        (await GetAsync<InterestRate>(June))!.Value.ShouldBe(Interest(10.50m));
    }

    [Test]
    public async Task ASalaryIncreaseForSomeoneWhoIsntAMemberIsRefused()
    {
        UserId anna = await SaveMemberAsync();
        UserId stranger = UserId.NewId();
        SalaryIncrease wrong = Salary((anna, 1, 5m), (stranger, 1, 5m));

        (await AddAsync(wrong, January)).Error.ShouldBeOfType<UnknownMemberError>().Member.ShouldBe(stranger);
        await AddAsync(Salary((anna, 1, 5m)), January);
        GlobalVariableEntry saved = (await HistoryAsync(GlobalVariableKind.SalaryIncrease)).ShouldHaveSingleItem();
        (await CorrectAsync(saved, wrong, January)).Error.ShouldBeOfType<UnknownMemberError>();

        (await HistoryAsync(GlobalVariableKind.SalaryIncrease)).ShouldBe([saved]);
    }

    private static SalaryIncrease Salary(params (UserId Member, int Month, decimal Percent)[] increases) =>
        SalaryIncrease.Create([.. increases.Select(increase => MonthlyIncrease.Create(increase.Member, increase.Month, increase.Percent).Value)]).Value;

    private Task<UserId> SaveMemberAsync() => WithAsync<IUserContext, UserId>(async users =>
    {
        User user = User.Create(new ExternalUserId($"external-{Guid.NewGuid():N}"), $"{Guid.NewGuid():N}@menlo.app", "Salary Test Member", TestClock.Start).Value;
        users.Users.Add(user);
        await users.SaveChangesAsync(Cancellation);
        return user.Id;
    });

    private Task<IReadOnlyList<GlobalVariableEntry>> HistoryAsync(GlobalVariableKind kind = GlobalVariableKind.InterestRate) =>
        WithAsync<IGlobalVariables, IReadOnlyList<GlobalVariableEntry>>(variables => variables.HistoryAsync(kind, Cancellation));

    private Task<Result<GlobalVariableSaved, GlobalVariableError>> CorrectAsync(GlobalVariableEntry entry, GlobalVariable value, DateOnly countsFrom) =>
        WithAsync<IGlobalVariables, Result<GlobalVariableSaved, GlobalVariableError>>(variables =>
            variables.CorrectAsync(entry.Id, entry.Version, value, countsFrom, Cancellation));

    private Task<Result<GlobalVariableSaved, GlobalVariableError>> RemoveAsync(GlobalVariableEntry entry) =>
        WithAsync<IGlobalVariables, Result<GlobalVariableSaved, GlobalVariableError>>(variables => variables.RemoveAsync(entry.Id, entry.Version, Cancellation));

    private static void ItShouldSayThatTheDateIsTaken(Result<GlobalVariableSaved, GlobalVariableError> added)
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

    private Task<Result<GlobalVariableSaved, GlobalVariableError>> AddAsync(GlobalVariable value, DateOnly countsFrom) =>
        WithAsync<IGlobalVariables, Result<GlobalVariableSaved, GlobalVariableError>>(variables => variables.AddAsync(value, countsFrom, Cancellation));

    private Task<Dated<T>?> GetAsync<T>(DateOnly? on = null) where T : IGlobalVariable =>
        WithAsync<IGlobalVariables, Dated<T>?>(variables => variables.GetAsync<T>(on, Cancellation));

    private async Task<TResult> WithAsync<TService, TResult>(Func<TService, Task<TResult>> act) where TService : notnull
    {
        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }
}

using Menlo.Application.Common;
using Menlo.Application.Statements;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Menlo.Application.Tests.Statements;

[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class StatementPersistenceTests(PersistenceFixture fixture)
{
    private static readonly UserId Member = UserId.NewId();
    private static readonly DateTimeOffset UploadedAt = new(2026, 12, 16, 7, 30, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private async Task<Statement> SaveAsync()
    {
        Statement statement = Statement.Import(
            Member,
            StatementLayout.ChequeAccount,
            StatementPeriod.Create(new DateOnly(2026, 11, 16), new DateOnly(2026, 12, 15)).Value,
            [
                new ReadStatementRow.Read(new MonthAndDay(11, 20), "Corner Shop", Rand(250.50m), StatementDirection.MoneyOut, Rand(-100m)),
                new ReadStatementRow.Unread("smudge"),
                new ReadStatementRow.Read(new MonthAndDay(12, 1), "Pay", Rand(1000m), StatementDirection.MoneyIn, Rand(900m))
            ],
            Member,
            UploadedAt).Value;

        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        IStatementContext statements = scope.ServiceProvider.GetRequiredService<IStatementContext>();
        statements.Statements.Add(statement);
        await statements.SaveChangesAsync(Cancellation);
        return statement;
    }

    [Test]
    public async Task AStatementIsSavedWithItsRowsInOrder()
    {
        Statement statement = await SaveAsync();

        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        Statement saved = await scope.ServiceProvider.GetRequiredService<IStatementContext>().Statements
            .Include(s => s.Rows.OrderBy(row => row.Position))
            .AsNoTracking()
            .SingleAsync(s => s.Id == statement.Id, Cancellation);

        ItShouldKeepTheStatement();
        ItShouldKeepTheRows();

        void ItShouldKeepTheStatement() => saved.ShouldSatisfyAllConditions(
            s => s.MemberId.ShouldBe(Member),
            s => s.Layout.ShouldBe(StatementLayout.ChequeAccount),
            s => s.FirstDay.ShouldBe(new DateOnly(2026, 11, 16)),
            s => s.LastDay.ShouldBe(new DateOnly(2026, 12, 15)),
            s => s.UploadedBy.ShouldBe(Member),
            s => s.UploadedAt.ShouldBe(UploadedAt),
            s => s.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId));

        void ItShouldKeepTheRows() => saved.Rows
            .Select(row => (row.Position, row.IsRead, row.Text, row.Date, row.Amount, row.Direction, row.BalanceAfter, row.BalanceFollows))
            .ShouldBe(statement.Rows
                .Select(row => (row.Position, row.IsRead, row.Text, row.Date, row.Amount, row.Direction, row.BalanceAfter, row.BalanceFollows)));
    }

    [Test]
    public async Task ADiscardedStatementIsGoneWithItsRows()
    {
        Statement statement = await SaveAsync();

        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        IStatementContext statements = scope.ServiceProvider.GetRequiredService<IStatementContext>();
        statements.Statements.Remove(await statements.Statements.SingleAsync(s => s.Id == statement.Id, Cancellation));
        await statements.SaveChangesAsync(Cancellation);

        MenloDbContext database = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        (await statements.Statements.AnyAsync(s => s.Id == statement.Id, Cancellation)).ShouldBeFalse();
        (await database.Set<StatementRow>().AnyAsync(row => row.StatementId == statement.Id, Cancellation)).ShouldBeFalse();
    }
}

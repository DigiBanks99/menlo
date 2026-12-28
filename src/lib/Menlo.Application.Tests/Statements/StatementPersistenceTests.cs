using CSharpFunctionalExtensions;
using Menlo.Application.Common;
using Menlo.Application.Statements;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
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
    public async Task WhatWasDecidedAboutARowIsSaved()
    {
        Statement statement = await SaveAsync();
        PaymentId payment = PaymentId.NewId();
        StatementRowTarget half = new(LineId.NewId(), null, Rand(500m));
        StatementRowTarget rest = new(null, CategoryId.NewId(), Rand(500m));

        await ChangeAsync(statement.Id, s => s.Choose(3, new StatementRowChoice.Payment(PaymentKind.IncomePayment, "Both", [half, rest])));
        Statement chosen = await ReadAsync(statement.Id);
        await ChangeAsync(statement.Id, s => s.ConfirmPayment(3, new StatementRowChoice.Payment(PaymentKind.Refund, null, [rest with { Amount = Rand(1000m) }]), payment));
        await ChangeAsync(statement.Id, s => s.MarkSeen(2));
        Statement decided = await ReadAsync(statement.Id);

        chosen.Rows[2].Choice.ShouldBeOfType<StatementRowChoice.Payment>().ShouldSatisfyAllConditions(
            choice => choice.Kind.ShouldBe(PaymentKind.IncomePayment),
            choice => choice.Note.ShouldBe("Both"),
            choice => choice.Splits.ShouldBe([half, rest]));
        chosen.Rows[0].Merchant.ShouldBe(MerchantKey.Of("corner shop"));
        chosen.Rows[1].Merchant.ShouldBeNull();
        decided.Version.ShouldBe(statement.Version + 3);
        decided.Rows[1].Decision.ShouldBe(StatementRowDecision.NotAPayment);
        decided.Rows[2].ShouldSatisfyAllConditions(
            row => row.Decision.ShouldBe(StatementRowDecision.Payment),
            row => row.Chosen.ShouldBeNull(),
            row => row.PaymentId.ShouldBe(payment),
            row => row.Payment!.Splits.Count.ShouldBe(1));
    }

    [Test]
    public async Task SuggestionsAreSavedAndLeaveTheVersionAlone()
    {
        Statement statement = await SaveAsync();
        LineId line = LineId.NewId();

        await ChangeAsync(statement.Id, s =>
        {
            s.Suggest(new Dictionary<int, LineId?> { [1] = line, [3] = null });
            s.TimeOutSuggesting();
            return UnitResult.Success<StatementError>();
        });
        Statement suggested = await ReadAsync(statement.Id);

        suggested.Version.ShouldBe(statement.Version);
        suggested.Suggestions.ShouldBe(StatementSuggestions.Waiting);
        suggested.SuggestionTimeouts.ShouldBe(1);
        suggested.Rows.Select(row => row.SuggestedLineId).ShouldBe([line, null, null]);
        suggested.Rows.Select(row => row.WasAskedAbout).ShouldBe([true, false, true]);
    }

    [Test]
    public async Task OfTwoChangesToOneStatementTheSecondIsRefused()
    {
        Statement statement = await SaveAsync();
        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        IStatementContext mine = scope.ServiceProvider.GetRequiredService<IStatementContext>();
        Statement open = await mine.Statements.Include(s => s.Rows).SingleAsync(s => s.Id == statement.Id, Cancellation);
        await ChangeAsync(statement.Id, s => s.Choose(1, new StatementRowChoice.NotAPayment()));

        open.Choose(3, new StatementRowChoice.NotAPayment());
        DbUpdateException refused = await Should.ThrowAsync<DbUpdateException>(() => mine.SaveChangesAsync(Cancellation));

        StatementConflicts.IsConflict(refused).ShouldBeTrue();
        (await ReadAsync(statement.Id)).Rows[2].Choice.ShouldBeNull();
    }

    [Test]
    public async Task APaymentStandsForOneRowOnly()
    {
        Statement statement = await SaveAsync();
        Statement other = await SaveAsync();
        StatementRowChoice.SameAs same = new(PaymentId.NewId());
        await ChangeAsync(statement.Id, s => s.Choose(1, same));

        DbUpdateException refused = await Should.ThrowAsync<DbUpdateException>(() => ChangeAsync(other.Id, s => s.Choose(1, same)));

        StatementConflicts.IsConflict(refused).ShouldBeTrue();
        StatementConflicts.IsConflict(new DbUpdateException("Something else")).ShouldBeFalse();
    }

    private async Task ChangeAsync(StatementId id, Func<Statement, UnitResult<StatementError>> change)
    {
        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        IStatementContext statements = scope.ServiceProvider.GetRequiredService<IStatementContext>();
        Statement statement = await statements.Statements.Include(s => s.Rows).SingleAsync(s => s.Id == id, Cancellation);
        change(statement).IsSuccess.ShouldBeTrue();
        await statements.SaveChangesAsync(Cancellation);
    }

    private async Task<Statement> ReadAsync(StatementId id)
    {
        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IStatementContext>().Statements
            .Include(s => s.Rows.OrderBy(row => row.Position))
            .AsNoTracking()
            .SingleAsync(s => s.Id == id, Cancellation);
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

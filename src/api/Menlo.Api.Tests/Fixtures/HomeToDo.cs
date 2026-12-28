using Menlo.Application.Receipts;
using Menlo.Application.Statements;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// Puts receipts and statements straight in the database, in the state a test of Home's tasks needs. Tests that use it
/// start from a host that empties both, and run one at a time.
/// </summary>
internal sealed class HomeToDo(IServiceProvider services, Guid member)
{
    private static readonly ReceiptReading Something = ReceiptReading.Empty with { Merchant = "Corner Shop" };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    /// <summary>A receipt that is ready to check.</summary>
    /// <param name="taken">The day its photo was sent, at noon.</param>
    /// <param name="read">The date read from it, or null when none was.</param>
    public Task<Guid> AddReceiptAsync(DateOnly taken, DateOnly? read = null) => AddAsync(Noon(taken), receipt =>
    {
        receipt.StartReading();
        receipt.Read(Something with { Date = read });
    });

    /// <summary>A receipt that couldn't be read.</summary>
    public Task<Guid> AddUnreadableReceiptAsync(DateTimeOffset taken) => AddAsync(taken, receipt =>
    {
        receipt.StartReading();
        receipt.Read(ReceiptReading.Empty);
    });

    /// <summary>A receipt that waits to be read, and one the agent is reading.</summary>
    public async Task AddReceiptsBeingReadAsync(DateOnly taken)
    {
        await AddAsync(Noon(taken), _ => { });
        await AddAsync(Noon(taken), receipt => receipt.StartReading());
    }

    /// <summary>A statement of one or more payments of R100.</summary>
    /// <param name="uploaded">The day it was uploaded, at noon.</param>
    /// <param name="lastDay">The last day it covers, or null while its days aren't known.</param>
    /// <param name="rows">How many rows it has.</param>
    /// <param name="layout">The kind of account.</param>
    /// <param name="finished">Whether every row is decided.</param>
    public async Task<Guid> AddStatementAsync(
        DateOnly uploaded,
        DateOnly? lastDay,
        int rows = 1,
        StatementLayout layout = StatementLayout.CreditCard,
        bool finished = false)
    {
        DateOnly paid = lastDay ?? uploaded;
        Money amount = Money.Create(100, "ZAR").Value;
        Statement statement = Statement.Import(
            new UserId(member),
            layout,
            lastDay is { } last ? StatementPeriod.Create(last.AddDays(-27), last).Value : null,
            [.. Enumerable.Range(1, rows).Select(row => new ReadStatementRow.Read(new MonthAndDay(paid.Month, paid.Day), $"Shop {row}", amount, StatementDirection.MoneyOut, null))],
            new UserId(member),
            Noon(uploaded)).Value;
        if (finished)
        {
            statement.SetAsideImported(statement.Rows.ToDictionary(row => row.Alike!, _ => 1));
        }

        using IServiceScope scope = services.CreateScope();
        IStatementContext context = scope.ServiceProvider.GetRequiredService<IStatementContext>();
        context.Statements.Add(statement);
        await context.SaveChangesAsync(Cancellation);
        return statement.Id.Value;
    }

    private static DateTimeOffset Noon(DateOnly day) => new(day, new TimeOnly(12, 0), TimeSpan.Zero);

    private async Task<Guid> AddAsync(DateTimeOffset taken, Action<Receipt> read)
    {
        Receipt receipt = Receipt.Send(taken.Year, new UserId(member), taken, [[1]], null).Value;
        read(receipt);

        using IServiceScope scope = services.CreateScope();
        IReceiptContext context = scope.ServiceProvider.GetRequiredService<IReceiptContext>();
        context.Receipts.Add(receipt);
        await context.SaveChangesAsync(Cancellation);
        return receipt.Id.Value;
    }
}

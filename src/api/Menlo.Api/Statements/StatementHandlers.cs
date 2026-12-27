using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Application.Auth;
using Menlo.Application.Statements;
using Menlo.Lib.Common;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Api.Statements;

/// <summary>
/// A statement in the list, without its rows.
/// </summary>
/// <param name="Id">The statement's id.</param>
/// <param name="MemberId">The member whose account it is.</param>
/// <param name="Layout">The kind of account.</param>
/// <param name="FirstDay">The first day it covers, or null until that is known.</param>
/// <param name="LastDay">The last day it covers, or null until that is known.</param>
/// <param name="UploadedAt">When it was uploaded.</param>
/// <param name="Rows">How many rows it has.</param>
public sealed record StatementSummary(
    Guid Id,
    Guid MemberId,
    StatementLayout Layout,
    DateOnly? FirstDay,
    DateOnly? LastDay,
    DateTimeOffset UploadedAt,
    int Rows);

/// <summary>
/// What can be done with statements: upload one, list them, get one, set the days it covers and discard it.
/// </summary>
public sealed class StatementHandlers(
    IStatementContext statements,
    MemberHandlers members,
    StatementReader reader,
    CurrentUser currentUser,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Reads an uploaded statement and saves its rows. The PDF is never saved, and a refused file leaves nothing behind.
    /// </summary>
    public async Task<Result<StatementId, StatementError>> UploadAsync(StatementUpload upload, CancellationToken cancellationToken)
    {
        if (upload.IsTooLarge)
        {
            return new StatementTooLargeError(StatementUpload.MaxPdfMegabytes);
        }

        if (upload.Pdf is null)
        {
            return new StatementFileMissingError();
        }

        if (upload.MemberId is not { } memberId
            || (await members.ListAsync(cancellationToken)).All(member => member.Id != memberId))
        {
            return new UnknownStatementMemberError();
        }

        Result<Statement, StatementError> imported = reader.Read(upload.Pdf).Bind(reading => Statement.Import(
            new UserId(memberId),
            reading.Layout,
            reading.Period,
            reading.Rows,
            currentUser.Value?.UserId ?? SystemUser.Id,
            timeProvider.GetUtcNow()));
        if (imported.IsFailure)
        {
            return imported.Error;
        }

        statements.Statements.Add(imported.Value);
        await statements.SaveChangesAsync(cancellationToken);

        return imported.Value.Id;
    }

    /// <summary>
    /// Lists the statements, newest first.
    /// </summary>
    public async Task<IReadOnlyList<StatementSummary>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await statements.Statements
            .AsNoTracking()
            .OrderByDescending(s => s.UploadedAt)
            .Select(s => new { s.Id, s.MemberId, s.Layout, s.FirstDay, s.LastDay, s.UploadedAt, Rows = s.Rows.Count })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(s => new StatementSummary(s.Id.Value, s.MemberId.Value, s.Layout, s.FirstDay, s.LastDay, s.UploadedAt, s.Rows))
        ];
    }

    /// <summary>
    /// Gets a statement with its rows in order, or null when there is no such statement.
    /// </summary>
    public Task<Statement?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Find(id).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Sets the days a statement covers, when they couldn't be read from it.
    /// </summary>
    public async Task<UnitResult<StatementError>> SetPeriodAsync(Guid id, StatementPeriod period, CancellationToken cancellationToken)
    {
        if (await Find(id).SingleOrDefaultAsync(cancellationToken) is not { } statement)
        {
            return new StatementNotFoundError();
        }

        UnitResult<StatementError> set = statement.SetPeriod(period);
        if (set.IsSuccess)
        {
            await statements.SaveChangesAsync(cancellationToken);
        }

        return set;
    }

    /// <summary>
    /// Deletes a statement and its rows for good. Returns false when it was already gone.
    /// </summary>
    public async Task<bool> DiscardAsync(Guid id, CancellationToken cancellationToken)
    {
        StatementId statementId = new(id);

        // The database deletes the rows with it
        return await statements.Statements.Where(s => s.Id == statementId).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    private IQueryable<Statement> Find(Guid id)
    {
        StatementId statementId = new(id);
        return statements.Statements
            .Include(s => s.Rows.OrderBy(row => row.Position))
            .Where(s => s.Id == statementId);
    }
}

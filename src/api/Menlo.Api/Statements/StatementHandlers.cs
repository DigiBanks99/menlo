using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Application.Auth;
using Menlo.Application.Statements;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.Abstractions;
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
/// <param name="Undecided">How many of them still have to be decided.</param>
public sealed record StatementSummary(
    Guid Id,
    Guid MemberId,
    StatementLayout Layout,
    DateOnly? FirstDay,
    DateOnly? LastDay,
    DateTimeOffset UploadedAt,
    int Rows,
    int Undecided)
{
    /// <summary>Whether every row is decided.</summary>
    public bool IsFinished => Undecided == 0;
}

/// <summary>
/// A statement with rows that still have to be decided.
/// </summary>
/// <param name="Id">The statement's id.</param>
/// <param name="MemberId">The member whose account it is.</param>
/// <param name="Layout">The kind of account.</param>
/// <param name="Day">The last day it covers, or the day it was uploaded until that is known.</param>
/// <param name="RowsToDecide">How many rows still have to be decided.</param>
public sealed record UnfinishedStatement(Guid Id, Guid MemberId, StatementLayout Layout, DateOnly Day, int RowsToDecide);

/// <summary>
/// What confirming a statement did.
/// </summary>
/// <param name="Recorded">How many payments it recorded.</param>
/// <param name="Matched">How many rows it matched with a payment that was already there.</param>
/// <param name="LeftOut">How many rows it left out of the budget.</param>
public sealed record StatementConfirmed(int Recorded, int Matched, int LeftOut);

/// <summary>Error indicating nothing was recorded, because some rows broke a rule.</summary>
/// <param name="rows">Why each row was refused, by its place on the statement.</param>
public sealed class StatementRowsRefusedError(IReadOnlyDictionary<int, string> rows)
    : StatementError("Statement.RowsRefused", "Nothing was recorded, because some rows need another look.")
{
    /// <summary>Gets why each row was refused, by its place on the statement.</summary>
    public IReadOnlyDictionary<int, string> Rows { get; } = rows;
}

/// <summary>
/// What can be done with statements: upload one, list them, get and review one, set the days it covers, decide its
/// rows, record them, and discard it.
/// </summary>
public sealed class StatementHandlers(
    IStatementContext statements,
    MemberHandlers members,
    StatementReader reader,
    StatementReviewer reviewer,
    PaymentHandlers payments,
    ReceiptEvents events,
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

        await SetAsideImportedAsync(imported.Value, cancellationToken);
        statements.Statements.Add(imported.Value);
        await statements.SaveChangesAsync(cancellationToken);
        events.Changed();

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
            .Select(s => new { s.Id, s.MemberId, s.Layout, s.FirstDay, s.LastDay, s.UploadedAt, Rows = s.Rows.Count, Undecided = s.Rows.Count(row => row.Decision == StatementRowDecision.Undecided) })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(s => new StatementSummary(s.Id.Value, s.MemberId.Value, s.Layout, s.FirstDay, s.LastDay, s.UploadedAt, s.Rows, s.Undecided))
        ];
    }

    /// <summary>
    /// Lists the statements with rows that still have to be decided, in the order they were uploaded.
    /// </summary>
    public async Task<IReadOnlyList<UnfinishedStatement>> ListUnfinishedAsync(CancellationToken cancellationToken)
    {
        var rows = await statements.Statements
            .AsNoTracking()
            .Where(s => s.Rows.Any(row => row.Decision == StatementRowDecision.Undecided))
            .OrderBy(s => s.UploadedAt)
            .Select(s => new { s.Id, s.MemberId, s.Layout, s.LastDay, s.UploadedAt, Undecided = s.Rows.Count(row => row.Decision == StatementRowDecision.Undecided) })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(s => new UnfinishedStatement(
                s.Id.Value, s.MemberId.Value, s.Layout, s.LastDay ?? BudgetCalendar.Today(s.UploadedAt), s.Undecided))
        ];
    }

    /// <summary>
    /// Counts the statements with rows that still have to be decided.
    /// </summary>
    public Task<int> CountWaitingAsync(CancellationToken cancellationToken) =>
        statements.Statements.CountAsync(s => s.Rows.Any(row => row.Decision == StatementRowDecision.Undecided), cancellationToken);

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
        if (set.IsFailure)
        {
            return set;
        }

        await SetAsideImportedAsync(statement, cancellationToken);
        return await SaveAsync(cancellationToken);
    }

    /// <summary>
    /// Works out what confirming would do to each row, or returns null when there is no such statement.
    /// </summary>
    public async Task<StatementReview?> ReviewAsync(Guid id, CancellationToken cancellationToken) =>
        await GetAsync(id, cancellationToken) is { } statement ? await reviewer.ReviewAsync(statement, cancellationToken) : null;

    /// <summary>
    /// Keeps what a member chose for a row, until they confirm. A choice that couldn't be recorded is refused, except that
    /// a payment may still be without a line.
    /// </summary>
    /// <param name="id">The statement.</param>
    /// <param name="position">The row's place on it.</param>
    /// <param name="version">The version of the statement the member was shown.</param>
    /// <param name="choice">What they chose.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The review with the choice in it, or why it is refused.</returns>
    public async Task<Result<StatementReview, Error>> ChooseAsync(
        Guid id,
        int position,
        int version,
        StatementRowChoice choice,
        CancellationToken cancellationToken)
    {
        Result<Statement, StatementError> found = await FindToChangeAsync(id, version, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Statement statement = found.Value;
        if (choice is StatementRowChoice.SameAs same
            && (await reviewer.ReviewAsync(statement, cancellationToken)).Row(position)?.Matches.Any(match => match.Id == same.PaymentId) != true)
        {
            return new StatementMatchGoneError();
        }

        UnitResult<StatementError> chosen = statement.Choose(position, choice);
        if (chosen.IsFailure)
        {
            return chosen.Error;
        }

        if (choice is StatementRowChoice.Payment { Splits.Count: > 0 } payment)
        {
            StatementRow row = statement.Rows.Single(r => r.Position == position);
            UnitResult<Error> check = await payments.CheckAsync(row.Date!.Value.Year, ToRequest(statement, row, payment), cancellationToken);
            if (check.IsFailure)
            {
                return check.Error;
            }
        }

        UnitResult<StatementError> saved = await SaveAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : await reviewer.ReviewAsync(statement, cancellationToken);
    }

    /// <summary>
    /// Marks a row that couldn't be read as seen.
    /// </summary>
    /// <param name="id">The statement.</param>
    /// <param name="position">The row's place on it.</param>
    /// <param name="version">The version of the statement the member was shown.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The review after it, or why it is refused.</returns>
    public async Task<Result<StatementReview, Error>> MarkSeenAsync(Guid id, int position, int version, CancellationToken cancellationToken)
    {
        Result<Statement, StatementError> found = await FindToChangeAsync(id, version, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        UnitResult<StatementError> seen = found.Value.MarkSeen(position);
        if (seen.IsSuccess)
        {
            seen = await SaveAsync(cancellationToken);
        }

        return seen.IsFailure ? seen.Error : await reviewer.ReviewAsync(found.Value, cancellationToken);
    }

    /// <summary>
    /// Decides every row that is ready, all in one save: payments are recorded, matches are linked and the rest is left out
    /// of the budget. When a row breaks a rule nothing is saved.
    /// </summary>
    /// <param name="id">The statement.</param>
    /// <param name="token">The <see cref="StatementReview.Token"/> of the review the member was shown.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What was done, or why nothing was.</returns>
    public async Task<Result<StatementConfirmed, StatementError>> ConfirmAsync(Guid id, string token, CancellationToken cancellationToken)
    {
        if (await Find(id).SingleOrDefaultAsync(cancellationToken) is not { } statement)
        {
            return new StatementNotFoundError();
        }

        StatementReview review = await reviewer.ReviewAsync(statement, cancellationToken);
        if (review.Token != token)
        {
            return new StatementChangedError();
        }

        StatementConfirmed confirmed = new(review.ToRecord, review.ToMatch, review.ToLeaveOut);
        Dictionary<int, string> refused = [];
        foreach (StatementRowReview row in review.Rows.Where(row => row.IsReady))
        {
            if (await ConfirmRowAsync(statement, row, cancellationToken) is { } problem)
            {
                refused[row.Row.Position] = problem.Message;
            }
        }

        if (refused.Count > 0)
        {
            return new StatementRowsRefusedError(refused);
        }

        UnitResult<StatementError> saved = await SaveAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : confirmed;
    }

    /// <summary>
    /// Deletes a statement and its rows for good, unless some of its rows are confirmed. Rows of other statements that were
    /// set aside because this one held them are offered again.
    /// </summary>
    public async Task<UnitResult<StatementError>> DiscardAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await Find(id).SingleOrDefaultAsync(cancellationToken) is not { } statement)
        {
            return new StatementNotFoundError();
        }

        if (!statement.CanBeDiscarded)
        {
            return new StatementConfirmedError();
        }

        // Tracked, so what one statement offers again counts for the next
        foreach (Statement other in (await FindOverlappingAsync(statement, tracked: true, cancellationToken)).OrderBy(other => other.UploadedAt))
        {
            List<Statement> around = await FindOverlappingAsync(other, tracked: true, cancellationToken);
            other.OfferAgain(around
                .Where(held => held.Id != statement.Id)
                .SelectMany(held => held.Rows)
                .Where(row => row.Alike is not null && row.Decision != StatementRowDecision.AlreadyImported)
                .CountBy(row => row.Alike!)
                .ToDictionary());
        }

        statements.Statements.Remove(statement);
        return await SaveAsync(cancellationToken);
    }

    private async Task<Error?> ConfirmRowAsync(Statement statement, StatementRowReview row, CancellationToken cancellationToken)
    {
        int position = row.Row.Position;
        switch (row.Choice)
        {
            case StatementRowChoice.SameAs same:
                return ErrorOf(statement.ConfirmMatch(position, row.Matches.Single(match => match.Id == same.PaymentId).Payment, same.PaymentId));

            case StatementRowChoice.Payment payment:
                Result<PaymentDto, Error> recorded = await payments.RecordAsync(
                    row.Row.Date!.Value.Year,
                    ToRequest(statement, row.Row, payment),
                    cancellationToken,
                    save: false);
                return recorded.IsFailure
                    ? recorded.Error
                    : ErrorOf(statement.ConfirmPayment(position, payment, new PaymentId(recorded.Value.Id)));

            default:
                return ErrorOf(statement.ConfirmNotAPayment(position));
        }

        static Error? ErrorOf(UnitResult<StatementError> result) => result.IsFailure ? result.Error : null;
    }

    // The review has already shown what the payment could be a duplicate of
    private static RecordPaymentRequest ToRequest(Statement statement, StatementRow row, StatementRowChoice.Payment payment) => new(
        payment.Kind,
        row.Date!.Value,
        row.Amount!.Value.Amount,
        statement.MemberId.Value,
        payment.Note,
        [.. payment.Splits.Select(split => new PaymentSplitRequest(split.LineId?.Value, split.CategoryId?.Value, split.Amount.Amount))],
        SaveAnyway: true);

    private async Task<Result<Statement, StatementError>> FindToChangeAsync(Guid id, int version, CancellationToken cancellationToken)
    {
        if (await Find(id).SingleOrDefaultAsync(cancellationToken) is not { } statement)
        {
            return new StatementNotFoundError();
        }

        return statement.Version == version ? statement : new StatementChangedError();
    }

    // Someone else's save can still land between the check and this one. It moved the version, or took the same payment
    private async Task<UnitResult<StatementError>> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await statements.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (StatementConflicts.IsConflict(exception))
        {
            return new StatementChangedError();
        }

        events.Changed();
        return UnitResult.Success<StatementError>();
    }

    // Only statements of the same account that share days can hold the same transaction
    private async Task SetAsideImportedAsync(Statement statement, CancellationToken cancellationToken)
    {
        if (statement.HasPeriod)
        {
            statement.SetAsideImported(CountRows(await FindOverlappingAsync(statement, tracked: false, cancellationToken)));
        }
    }

    private async Task<List<Statement>> FindOverlappingAsync(Statement statement, bool tracked, CancellationToken cancellationToken)
    {
        if (!statement.HasPeriod)
        {
            return [];
        }

        IQueryable<Statement> others = statements.Statements
            .Include(other => other.Rows)
            .Where(other => other.Id != statement.Id
                            && other.MemberId == statement.MemberId
                            && other.Layout == statement.Layout
                            && other.FirstDay <= statement.LastDay
                            && other.LastDay >= statement.FirstDay);

        return await (tracked ? others : others.AsNoTracking()).ToListAsync(cancellationToken);
    }

    // The most any one statement holds: each holds every transaction of the days it covers, so they aren't added up
    private static Dictionary<AlikeRows, int> CountRows(IEnumerable<Statement> held) => held
        .SelectMany(statement => statement.Rows.Where(row => row.Alike is not null).GroupBy(row => row.Alike!).Select(alike => (alike.Key, Count: alike.Count())))
        .GroupBy(alike => alike.Key)
        .ToDictionary(alike => alike.Key, alike => alike.Max(count => count.Count));

    private IQueryable<Statement> Find(Guid id)
    {
        StatementId statementId = new(id);
        return statements.Statements
            .Include(s => s.Rows.OrderBy(row => row.Position))
            .Where(s => s.Id == statementId);
    }
}

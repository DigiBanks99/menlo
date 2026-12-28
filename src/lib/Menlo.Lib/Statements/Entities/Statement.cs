using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Statements.Entities;

/// <summary>
/// Aggregate root for a statement: the rows read from one member's FNB statement. The PDF itself is never kept.
/// Discarding a statement deletes it, rows and all.
/// </summary>
public sealed class Statement : IAggregateRoot<StatementId>, IAuditable
{
    private const int MaxSuggestionTimeouts = 2;

    private readonly List<StatementRow> _rows = [];

    private Statement(StatementId id, UserId memberId, StatementLayout layout, UserId uploadedBy, DateTimeOffset uploadedAt)
    {
        Id = id;
        MemberId = memberId;
        Layout = layout;
        UploadedBy = uploadedBy;
        UploadedAt = uploadedAt;
    }

    /// <summary>Gets the unique identifier for this statement.</summary>
    public StatementId Id { get; }

    /// <summary>Gets the member whose account it is.</summary>
    public UserId MemberId { get; }

    /// <summary>Gets the kind of account it is for.</summary>
    public StatementLayout Layout { get; }

    /// <summary>Gets the member who uploaded it.</summary>
    public UserId UploadedBy { get; }

    /// <summary>Gets when it was uploaded.</summary>
    public DateTimeOffset UploadedAt { get; }

    /// <summary>Gets the first day it covers, or null until that is known.</summary>
    public DateOnly? FirstDay { get; private set; }

    /// <summary>Gets the last day it covers, or null until that is known.</summary>
    public DateOnly? LastDay { get; private set; }

    /// <summary>
    /// Gets a number that goes up with every change, so a save made against rows someone else has since changed can be
    /// refused.
    /// </summary>
    public int Version { get; private set; }

    /// <summary>Gets where the agent is with suggesting lines for its new merchants.</summary>
    public StatementSuggestions Suggestions { get; private set; }

    /// <summary>Gets how many times in a row the model ran out of time while suggesting lines.</summary>
    public int SuggestionTimeouts { get; private set; }

    /// <summary>Gets whether the days it covers are known, and so its rows have dates.</summary>
    public bool HasPeriod => FirstDay is not null && LastDay is not null;

    /// <summary>Gets the rows, in statement order. Not loaded unless asked for.</summary>
    public IReadOnlyList<StatementRow> Rows => _rows.AsReadOnly();

    /// <summary>Gets whether every row is decided. Needs the rows loaded.</summary>
    public bool IsFinished => _rows.TrueForAll(row => row.IsDecided);

    /// <summary>
    /// Gets whether it can still be discarded: until a row is confirmed. From then on its rows are the record that stops
    /// the same money from being recorded twice. Needs the rows loaded.
    /// </summary>
    public bool CanBeDiscarded => !_rows.Exists(row => row.IsConfirmed);

    // IAuditable
    private AuditInfo _audit;

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);

    /// <summary>
    /// Imports the rows read from a statement. Each balance is checked against the one before it.
    /// </summary>
    /// <param name="memberId">The member whose account it is.</param>
    /// <param name="layout">The kind of account.</param>
    /// <param name="period">The days it covers, or null when they couldn't be read.</param>
    /// <param name="rows">The rows, in statement order.</param>
    /// <param name="uploadedBy">The member who uploaded it.</param>
    /// <param name="uploadedAt">When it was uploaded.</param>
    /// <returns>The statement, or why it is refused.</returns>
    public static Result<Statement, StatementError> Import(
        UserId memberId,
        StatementLayout layout,
        StatementPeriod? period,
        IReadOnlyList<ReadStatementRow> rows,
        UserId uploadedBy,
        DateTimeOffset uploadedAt)
    {
        if (rows.Count == 0)
        {
            return new NoStatementRowsError();
        }

        Statement statement = new(StatementId.NewId(), memberId, layout, uploadedBy, uploadedAt);
        Money? balance = null;
        foreach (ReadStatementRow row in rows)
        {
            StatementRow added = StatementRow.From(statement.Id, statement._rows.Count + 1, row, balance);
            statement._rows.Add(added);
            balance = added.BalanceAfter ?? balance;
        }

        // Days that don't fit the rows were misread, so the member is asked for them instead
        if (period is not null)
        {
            _ = statement.SetPeriod(period);
        }

        return statement;
    }

    /// <summary>
    /// Sets the days the statement covers, which gives each row its date. Needs the rows loaded.
    /// </summary>
    /// <param name="period">The first and last day.</param>
    public UnitResult<StatementError> SetPeriod(StatementPeriod period)
    {
        if (HasPeriod)
        {
            return new StatementPeriodKnownError();
        }

        foreach (StatementRow row in _rows)
        {
            if (row.PrintedDay is { } day && period.DateOf(day) is null)
            {
                return new StatementPeriodMissesDayError(day);
            }
        }

        FirstDay = period.FirstDay;
        LastDay = period.LastDay;
        _rows.ForEach(row => row.DateIn(period));
        Version++;
        return UnitResult.Success<StatementError>();
    }

    /// <summary>
    /// Sets aside the rows other statements already hold, counting rows that are alike: when the other statements hold
    /// two and this one three, one is left to review. Rows that are confirmed stay as they are, and a row set aside
    /// before is offered again when nothing holds it any more. Needs the rows loaded.
    /// </summary>
    /// <param name="heldElsewhere">How many rows of each kind the other statements hold.</param>
    public void SetAsideImported(IReadOnlyDictionary<AlikeRows, int> heldElsewhere)
    {
        foreach (IGrouping<AlikeRows, StatementRow> alike in _rows.Where(row => row.Alike is not null).GroupBy(row => row.Alike!))
        {
            int held = heldElsewhere.GetValueOrDefault(alike.Key);

            // The rows the member has already looked at are the last to be set aside
            foreach ((int index, StatementRow row) in alike.Where(row => !row.IsConfirmed).OrderBy(row => row.Choice is not null).Index())
            {
                row.SetAside(index < held);
            }
        }

        Version++;
    }

    /// <summary>
    /// Offers rows that were set aside again, once the statement that held them is gone. As many stay set aside as other
    /// statements still offer or have confirmed. Needs the rows loaded.
    /// </summary>
    /// <param name="countedElsewhere">How many of each row the other statements hold that aren't set aside there.</param>
    public void OfferAgain(IReadOnlyDictionary<AlikeRows, int> countedElsewhere)
    {
        List<StatementRow> again =
        [
            .. _rows
                .Where(row => row.Decision == StatementRowDecision.AlreadyImported)
                .GroupBy(row => row.Alike!)
                .SelectMany(alike => alike.Skip(countedElsewhere.GetValueOrDefault(alike.Key)))
        ];
        if (again.Count == 0)
        {
            return;
        }

        again.ForEach(row => row.SetAside(false));
        Suggestions = StatementSuggestions.Waiting;
        SuggestionTimeouts = 0;
        Version++;
    }

    /// <summary>
    /// Keeps what the member chose for a row, until they confirm. Needs the rows loaded.
    /// </summary>
    /// <param name="position">The row's place on the statement.</param>
    /// <param name="choice">What the member chose.</param>
    public UnitResult<StatementError> Choose(int position, StatementRowChoice choice) =>
        Change(position, row => row.Choose(choice));

    /// <summary>
    /// Marks a row that couldn't be read as seen, which decides it. Needs the rows loaded.
    /// </summary>
    /// <param name="position">The row's place on the statement.</param>
    public UnitResult<StatementError> MarkSeen(int position) => Change(position, row => row.MarkSeen());

    /// <summary>
    /// Confirms a row as a payment that was recorded for it. Needs the rows loaded.
    /// </summary>
    /// <param name="position">The row's place on the statement.</param>
    /// <param name="payment">What was recorded.</param>
    /// <param name="paymentId">The payment.</param>
    public UnitResult<StatementError> ConfirmPayment(int position, StatementRowChoice.Payment payment, PaymentId paymentId) =>
        Change(position, row => row.Confirm(StatementRowDecision.Payment, payment, paymentId));

    /// <summary>
    /// Confirms a row as the same money as a payment typed in by hand. The row keeps what that payment is on, so the next
    /// row from the same merchant can follow it. Needs the rows loaded.
    /// </summary>
    /// <param name="position">The row's place on the statement.</param>
    /// <param name="payment">What the payment is.</param>
    /// <param name="paymentId">The payment.</param>
    public UnitResult<StatementError> ConfirmMatch(int position, StatementRowChoice.Payment payment, PaymentId paymentId) =>
        Change(position, row => row.Confirm(StatementRowDecision.Matched, payment, paymentId));

    /// <summary>
    /// Confirms that a row isn't a payment, so it stays out of the budget. Needs the rows loaded.
    /// </summary>
    /// <param name="position">The row's place on the statement.</param>
    public UnitResult<StatementError> ConfirmNotAPayment(int position) =>
        Change(position, row => row.Confirm(StatementRowDecision.NotAPayment, null, null));

    /// <summary>
    /// Keeps the lines the agent suggests on the rows it was asked about, except where the member has chosen since. The
    /// version stays, because a suggestion never changes a choice: a save the member makes meanwhile still goes through.
    /// Needs the rows loaded.
    /// </summary>
    /// <param name="lines">The line for each row asked about, by its place, or null where the agent wasn't sure.</param>
    public void Suggest(IReadOnlyDictionary<int, LineId?> lines)
    {
        foreach (StatementRow row in _rows)
        {
            if (lines.TryGetValue(row.Position, out LineId? line))
            {
                row.Suggest(line);
            }
        }

        SuggestionTimeouts = 0;
    }

    /// <summary>
    /// Records that the agent has nothing more to be asked about.
    /// </summary>
    public void FinishSuggesting() => Suggestions = StatementSuggestions.Done;

    /// <summary>
    /// Records that the model ran out of time. It is asked once more, and the second time in a row ends it.
    /// </summary>
    public void TimeOutSuggesting()
    {
        SuggestionTimeouts++;
        if (SuggestionTimeouts >= MaxSuggestionTimeouts)
        {
            Suggestions = StatementSuggestions.Failed;
        }
    }

    private UnitResult<StatementError> Change(int position, Func<StatementRow, UnitResult<StatementError>> change)
    {
        if (_rows.Find(row => row.Position == position) is not { } row)
        {
            return new StatementRowNotFoundError(position);
        }

        UnitResult<StatementError> changed = change(row);
        if (changed.IsSuccess)
        {
            Version++;
        }

        return changed;
    }
}

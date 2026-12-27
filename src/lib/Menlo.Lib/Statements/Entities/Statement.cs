using CSharpFunctionalExtensions;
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

    /// <summary>Gets whether the days it covers are known, and so its rows have dates.</summary>
    public bool HasPeriod => FirstDay is not null && LastDay is not null;

    /// <summary>Gets the rows, in statement order. Not loaded unless asked for.</summary>
    public IReadOnlyList<StatementRow> Rows => _rows.AsReadOnly();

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
        return UnitResult.Success<StatementError>();
    }
}

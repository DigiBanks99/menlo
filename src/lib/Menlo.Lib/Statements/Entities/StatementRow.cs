using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Statements.Entities;

/// <summary>
/// One row of a statement, in the order the statement prints it. A row that couldn't be read holds only its text.
/// </summary>
public sealed class StatementRow
{
    /// <summary>The longest text a row keeps.</summary>
    public const int MaxTextLength = 500;

    // For EF Core
    private StatementRow(StatementId statementId, int position, bool isRead, string text)
    {
        StatementId = statementId;
        Position = position;
        IsRead = isRead;
        Text = text;
    }

    /// <summary>Gets the statement this row is on.</summary>
    public StatementId StatementId { get; }

    /// <summary>Gets the row's place on the statement, from 1.</summary>
    public int Position { get; }

    /// <summary>Gets whether the row was understood. When it wasn't, only <see cref="Text"/> is set.</summary>
    public bool IsRead { get; }

    /// <summary>Gets the row's description or, for an unread row, the whole line as read.</summary>
    public string Text { get; }

    /// <summary>Gets the month the statement prints, or null for an unread row.</summary>
    public int? Month { get; private init; }

    /// <summary>Gets the day of the month the statement prints, or null for an unread row.</summary>
    public int? Day { get; private init; }

    /// <summary>Gets the row's date, or null for an unread row or while the days the statement covers aren't known.</summary>
    public DateOnly? Date { get; private set; }

    /// <summary>Gets the amount, above zero, or null for an unread row.</summary>
    public Money? Amount { get; private init; }

    /// <summary>Gets which way the money went, or null for an unread row.</summary>
    public StatementDirection? Direction { get; private init; }

    /// <summary>Gets the balance after the row, negative when overdrawn. Null for an unread row and on a credit card.</summary>
    public Money? BalanceAfter { get; private init; }

    /// <summary>
    /// Gets whether the balance is the one before it with this row's amount added or taken off. Null when there is
    /// nothing to compare: the first row, an unread row, or a credit card.
    /// </summary>
    public bool? BalanceFollows { get; private init; }

    /// <summary>Gets the day and month the statement prints, or null for an unread row.</summary>
    public MonthAndDay? PrintedDay => Month is { } month && Day is { } day ? new MonthAndDay(month, day) : null;

    internal static StatementRow From(StatementId statementId, int position, ReadStatementRow row, Money? balanceBefore) => row switch
    {
        ReadStatementRow.Read read => FromRead(statementId, position, read, balanceBefore),
        ReadStatementRow.Unread unread => new StatementRow(statementId, position, isRead: false, Shorten(unread.Text)),
        _ => throw new ArgumentOutOfRangeException(nameof(row))
    };

    internal void DateIn(StatementPeriod period) => Date = PrintedDay is { } day ? period.DateOf(day) : null;

    private static StatementRow FromRead(StatementId statementId, int position, ReadStatementRow.Read read, Money? balanceBefore)
    {
        (StatementDirection direction, bool? follows) = CheckBalance(read, balanceBefore);

        return new StatementRow(statementId, position, isRead: true, Shorten(read.Description))
        {
            Month = read.Day.Month,
            Day = read.Day.Day,
            Amount = read.Amount,
            Direction = direction,
            BalanceAfter = read.BalanceAfter,
            BalanceFollows = follows
        };
    }

    // The balance decides the direction when it moved by the amount. A statement that marks the row the other way is
    // still flagged, because one of the two was misread
    private static (StatementDirection Direction, bool? Follows) CheckBalance(ReadStatementRow.Read read, Money? balanceBefore)
    {
        if (read.BalanceAfter is not { } after || balanceBefore is not { } before)
        {
            return (read.Direction, null);
        }

        decimal moved = after.Amount - before.Amount;
        if (Math.Abs(moved) != read.Amount.Amount)
        {
            return (read.Direction, false);
        }

        StatementDirection direction = moved > 0 ? StatementDirection.MoneyIn : StatementDirection.MoneyOut;
        return (direction, direction == read.Direction);
    }

    private static string Shorten(string text) => text.Length <= MaxTextLength ? text : text[..MaxTextLength];
}

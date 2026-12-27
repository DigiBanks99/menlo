using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Enums;

namespace Menlo.Lib.Statements.ValueObjects;

/// <summary>
/// One row as read from a statement's PDF, before it is checked against the row before it. It is either a
/// <see cref="Read"/> or an <see cref="Unread"/> row.
/// </summary>
public abstract record ReadStatementRow
{
    private ReadStatementRow()
    {
    }

    /// <summary>
    /// A row that was understood.
    /// </summary>
    /// <param name="Day">The day of the purchase when the statement prints it, otherwise the day it was posted.</param>
    /// <param name="Description">What the statement says it is, without any card number.</param>
    /// <param name="Amount">The amount, above zero.</param>
    /// <param name="Direction">Whether the statement marks it as money in or money out.</param>
    /// <param name="BalanceAfter">The account's balance after it, negative when overdrawn. Null on a credit card.</param>
    public sealed record Read(
        MonthAndDay Day,
        string Description,
        Money Amount,
        StatementDirection Direction,
        Money? BalanceAfter) : ReadStatementRow;

    /// <summary>
    /// A line of the table that wasn't understood.
    /// </summary>
    /// <param name="Text">The line as read, without any card number.</param>
    public sealed record Unread(string Text) : ReadStatementRow;
}

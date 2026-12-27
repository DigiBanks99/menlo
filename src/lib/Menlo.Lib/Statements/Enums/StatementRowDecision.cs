namespace Menlo.Lib.Statements.Enums;

/// <summary>
/// What was decided about a statement's row.
/// </summary>
public enum StatementRowDecision
{
    /// <summary>Nothing yet: the row waits for a member.</summary>
    Undecided,

    /// <summary>A payment was recorded for it.</summary>
    Payment,

    /// <summary>It is the same money as a payment that was typed in by hand.</summary>
    Matched,

    /// <summary>It stays out of the budget. An unread row that was seen counts as this.</summary>
    NotAPayment,

    /// <summary>Another statement already holds it.</summary>
    AlreadyImported
}

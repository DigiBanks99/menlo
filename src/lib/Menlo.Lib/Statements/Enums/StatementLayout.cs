namespace Menlo.Lib.Statements.Enums;

/// <summary>
/// The kind of account a statement is for, which decides how its table is laid out.
/// </summary>
public enum StatementLayout
{
    /// <summary>A cheque account: each row has the balance after it.</summary>
    ChequeAccount,

    /// <summary>A credit card: rows have no balance.</summary>
    CreditCard
}

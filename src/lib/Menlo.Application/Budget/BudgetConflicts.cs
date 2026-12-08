using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Menlo.Application.Budget;

/// <summary>
/// Tells a save that lost a race with someone else's change to the same budget from a save that failed for another
/// reason.
/// </summary>
public static class BudgetConflicts
{
    /// <summary>
    /// Whether a save failed because the budget changed under it. Either the budget's version had moved, or the
    /// database refused a row first: the other change had already taken the name, the amount or the line the save
    /// wrote, or had removed what it points at.
    /// </summary>
    /// <param name="exception">What the save threw.</param>
    /// <returns><see langword="true"/> for a lost race.</returns>
    public static bool IsConflict(Exception exception) => exception switch
    {
        DbUpdateConcurrencyException => true,
        DbUpdateException { InnerException: PostgresException { SchemaName: "budget" } postgres } =>
            postgres.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.UniqueViolation,
        _ => false
    };
}

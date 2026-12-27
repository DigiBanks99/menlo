using Menlo.Application.Statements.EntityConfigurations;
using Menlo.Lib.Statements.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Menlo.Application.Statements;

/// <summary>
/// Tells a save that lost a race over a statement from any other failure.
/// </summary>
public static class StatementConflicts
{
    /// <summary>
    /// Whether a save failed because the statement changed under it, or because another row was given the same payment.
    /// </summary>
    /// <param name="exception">What the save threw.</param>
    /// <returns><see langword="true"/> for a lost race.</returns>
    public static bool IsConflict(DbUpdateException exception) => exception switch
    {
        DbUpdateConcurrencyException conflict => conflict.Entries.Any(entry => entry.Entity is Statement or StatementRow or StatementRowSplit),
        { InnerException: PostgresException postgres } => postgres.SqlState == PostgresErrorCodes.UniqueViolation
            && postgres.ConstraintName == StatementRowEntityTypeConfiguration.PaymentIndexName,
        _ => false
    };
}

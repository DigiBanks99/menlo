using Menlo.Lib.Statements.Entities;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Statements;

public interface IStatementContext
{
    /// <summary>
    /// The statements. Their rows are loaded only when included, and change only through their statement.
    /// </summary>
    DbSet<Statement> Statements { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

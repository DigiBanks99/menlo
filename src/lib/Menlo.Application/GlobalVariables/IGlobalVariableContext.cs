using Menlo.Lib.GlobalVariables.Entities;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.GlobalVariables;

public interface IGlobalVariableContext
{
    /// <summary>
    /// Every value of every global variable. Features ask <see cref="Menlo.Lib.GlobalVariables.IGlobalVariables"/> instead.
    /// </summary>
    DbSet<GlobalVariableValue> GlobalVariableValues { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

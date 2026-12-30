using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

public interface IPurchaseContext
{
    /// <summary>
    /// What was bought, each always with its items. Other features ask <see cref="Menlo.Lib.Purchases.IPurchases"/> instead.
    /// </summary>
    DbSet<Purchase> Purchases { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

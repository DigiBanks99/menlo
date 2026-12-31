using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Menlo.Application.Purchases;

public interface IPurchaseContext
{
    /// <summary>
    /// What was bought, each always with its items. Other features ask <see cref="Menlo.Lib.Purchases.IPurchases"/> instead.
    /// </summary>
    DbSet<Purchase> Purchases { get; }

    /// <summary>
    /// The groups products are in.
    /// </summary>
    DbSet<ProductGroup> ProductGroups { get; }

    /// <summary>
    /// The products the household has named.
    /// </summary>
    DbSet<Product> Products { get; }

    /// <summary>
    /// What members said the texts of each shop are.
    /// </summary>
    DbSet<Spelling> Spellings { get; }

    /// <summary>
    /// What each sorted item is.
    /// </summary>
    DbSet<ItemMatch> ItemMatches { get; }

    /// <summary>
    /// The texts that members don't want to sort now.
    /// </summary>
    DbSet<PutOffText> PutOffTexts { get; }

    /// <summary>
    /// The meaning of the texts that the search by meaning compares.
    /// </summary>
    DbSet<TextVector> TextVectors { get; }

    /// <summary>
    /// What the matches of the searches were made with, at most one.
    /// </summary>
    DbSet<MatchingRun> MatchingRuns { get; }

    /// <summary>
    /// The change tracker's entry for an entity, to let go of a change that lost a race.
    /// </summary>
    EntityEntry Entry(object entity);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

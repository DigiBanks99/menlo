using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// Finds the likely products of a text by its spelling, and by its meaning when that is known. It never waits for a model.
/// </summary>
/// <param name="context">Where the products are.</param>
/// <param name="spelling">The search by spelling.</param>
/// <param name="meaning">The search by meaning.</param>
internal sealed class ProductSearch(IPurchaseContext context, SpellingSearch spelling, MeaningSearch meaning) : IProductSearch
{
    private const int Most = 10;

    // More than are shown, because the name decides between those with the same score, and some may just have been removed
    private const int Named = 200;

    /// <inheritdoc />
    public async Task<IReadOnlyList<LikelyProduct>> FindAsync(string text, CancellationToken cancellationToken)
    {
        Dictionary<ProductId, double> best = SearchRule.Rank(await spelling.FindAsync(text, cancellationToken), meaning.Find(text))
            .Where(found => found.Score > 0)
            .Take(Named)
            .ToDictionary(found => found.Id, found => found.Score);
        if (best.Count == 0)
        {
            return [];
        }

        var products = await context.Products
            .Where(product => best.Keys.Contains(product.Id))
            .LeftJoin(context.ProductGroups, product => product.GroupId, group => group.Id, (product, group) => new { product.Id, product.Name, Group = group!.Name })
            .ToListAsync(cancellationToken);

        return
        [
            .. products
                .Select(product => new LikelyProduct(product.Id, product.Name, product.Group, best[product.Id]))
                .OrderByDescending(product => product.Score)
                .ThenBy(product => product.Name, StringComparer.OrdinalIgnoreCase)
                .Take(Most)
        ];
    }
}

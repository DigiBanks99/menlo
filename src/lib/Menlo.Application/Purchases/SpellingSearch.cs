using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// Finds products by how alike the spelling is, with PostgreSQL's trigrams. A product scores by its best spelling at any shop,
/// or by its name when that is better.
/// </summary>
/// <param name="context">Where the products and spellings are.</param>
public sealed class SpellingSearch(IPurchaseContext context) : IProductSearch
{
    private const int Most = 10;
    private const int FirstRead = 100;

    /// <inheritdoc />
    public async Task<IReadOnlyList<LikelyProduct>> FindAsync(string text, CancellationToken cancellationToken)
    {
        string compared = ComparedText.Of(SpellingText.Of(text));
        List<Scored> names = await context.Products
            .OrderBy(product => EF.Functions.TrigramsSimilarityDistance(product.Name, compared))
            .Take(Most)
            .Select(product => new Scored(product.Id, EF.Functions.TrigramsSimilarity(product.Name, compared)))
            .ToListAsync(cancellationToken);

        Dictionary<ProductId, double> best = names
            .Concat(await BestSpellingsAsync(compared, cancellationToken))
            .Where(found => found.Score > 0)
            .GroupBy(found => found.Id)
            .Select(found => new Scored(found.Key, found.Max(same => same.Score)))
            .OrderByDescending(found => found.Score)
            .Take(Most)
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
        ];
    }

    // The index gives the closest spellings first, but a product can have many. More are read until there are enough
    // products, or nothing else is alike
    private async Task<IReadOnlyList<Scored>> BestSpellingsAsync(string compared, CancellationToken cancellationToken)
    {
        for (int count = FirstRead; ; count *= 10)
        {
            List<Scored> closest = await context.Spellings
                .Where(spelling => spelling.ProductId != null)
                .OrderBy(spelling => EF.Functions.TrigramsSimilarityDistance(spelling.ComparedText, compared))
                .Take(count)
                .Select(spelling => new Scored(spelling.ProductId!.Value, EF.Functions.TrigramsSimilarity(spelling.ComparedText, compared)))
                .ToListAsync(cancellationToken);
            if (closest.Count < count || closest[^1].Score <= 0 || closest.DistinctBy(found => found.Id).Count() >= Most)
            {
                return closest;
            }
        }
    }

    private sealed record Scored(ProductId Id, double Score);
}

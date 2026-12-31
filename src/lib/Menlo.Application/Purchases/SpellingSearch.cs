using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// Finds products by how alike the spelling is, with PostgreSQL's trigrams. A product scores by its best spelling at any shop,
/// or by its name when that is better.
/// </summary>
/// <param name="context">Where the products and spellings are.</param>
public sealed class SpellingSearch(IPurchaseContext context)
{
    private const int Enough = 10;
    private const int FirstRead = 100;

    /// <summary>
    /// Finds the products whose spelling is like a text.
    /// </summary>
    /// <param name="text">The text, as it was printed.</param>
    /// <param name="cancellationToken">A token to cancel the search.</param>
    /// <returns>Each product once, the best first. The ten best are always among them. It is empty when nothing is like the
    /// text.</returns>
    public async Task<IReadOnlyList<ScoredProduct>> FindAsync(string text, CancellationToken cancellationToken)
    {
        string compared = ComparedText.Of(SpellingText.Of(text));
        List<ScoredProduct> names = await context.Products
            .OrderBy(product => EF.Functions.TrigramsSimilarityDistance(product.Name, compared))
            .ThenBy(product => product.Name)
            .Take(Enough)
            .Select(product => new ScoredProduct(product.Id, EF.Functions.TrigramsSimilarity(product.Name, compared)))
            .ToListAsync(cancellationToken);

        return
        [
            .. names
                .Concat(await BestSpellingsAsync(compared, cancellationToken))
                .Where(found => found.Score > 0)
                .GroupBy(found => found.Id)
                .Select(found => new ScoredProduct(found.Key, found.Max(same => same.Score)))
                .OrderByDescending(found => found.Score)
        ];
    }

    // The index gives the closest spellings first, but a product can have many. More are read until there are enough
    // products, or nothing else is alike
    private async Task<IReadOnlyList<ScoredProduct>> BestSpellingsAsync(string compared, CancellationToken cancellationToken)
    {
        for (int count = FirstRead; ; count *= 10)
        {
            List<ScoredProduct> closest = await context.Spellings
                .Where(spelling => spelling.ProductId != null)
                .OrderBy(spelling => EF.Functions.TrigramsSimilarityDistance(spelling.ComparedText, compared))
                .Take(count)
                .Select(spelling => new ScoredProduct(spelling.ProductId!.Value, EF.Functions.TrigramsSimilarity(spelling.ComparedText, compared)))
                .ToListAsync(cancellationToken);
            if (closest.Count < count || closest[^1].Score <= 0 || closest.DistinctBy(found => found.Id).Count() >= Enough)
            {
                return closest;
            }
        }
    }
}

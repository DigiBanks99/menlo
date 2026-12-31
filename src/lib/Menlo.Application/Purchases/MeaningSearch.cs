using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Application.Purchases;

/// <summary>
/// Finds products by how alike the meaning is. A product scores by its best spelling at any shop, or by its name when that is
/// better. All vectors are in memory: <see cref="SearchMatching"/> puts them there, and nothing here waits for a model.
/// </summary>
public sealed class MeaningSearch
{
    private volatile Comparable? _known;

    /// <summary>
    /// Finds the products whose meaning is like a text.
    /// </summary>
    /// <param name="text">The text, as it was printed.</param>
    /// <returns>Every product once, the best first. It is empty when the meaning of the text isn't known: the search is off,
    /// the model is away, or it didn't get to the text yet.</returns>
    public IReadOnlyList<ScoredProduct> Find(string text)
    {
        if (_known is not { } known || !known.Items.TryGetValue(EmbeddedText.OfItem(text), out TextVector? item))
        {
            return [];
        }

        Dictionary<ProductId, double> best = [];
        foreach ((ProductId id, TextVector vector) in known.Products)
        {
            double score = vector.SimilarityTo(item);
            if (!best.TryGetValue(id, out double other) || score > other)
            {
                best[id] = score;
            }
        }

        return [.. best.Select(found => new ScoredProduct(found.Key, found.Value)).OrderByDescending(found => found.Score)];
    }

    /// <summary>The vectors that were read or made, by their text. Only the one worker that matches uses them.</summary>
    internal Dictionary<string, TextVector> Vectors { get; } = new(StringComparer.Ordinal);

    /// <summary>The model that made the vectors, or <see langword="null"/> before any were read.</summary>
    internal string? Model { get; set; }

    /// <summary>Compares with these from now on.</summary>
    internal void Use(IReadOnlyList<(ProductId Id, TextVector Vector)> products, IReadOnlyDictionary<string, TextVector> items) =>
        _known = new Comparable(products, items);

    /// <summary>Finds nothing until there is something to compare with again.</summary>
    public void Pause() => _known = null;

    private sealed record Comparable(IReadOnlyList<(ProductId Id, TextVector Vector)> Products, IReadOnlyDictionary<string, TextVector> Items);
}

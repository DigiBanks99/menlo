using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases;

/// <summary>
/// A product that a search found.
/// </summary>
/// <param name="Id">The product.</param>
/// <param name="Score">How alike they are, from 0 to 1.</param>
public readonly record struct ScoredProduct(ProductId Id, double Score);

/// <summary>
/// What Menlo makes of its two searches: the one by spelling and the one by meaning.
/// </summary>
public static class SearchRule
{
    /// <summary>Raise it with any change to what is matched here, so that Menlo looks again at what it matched before.</summary>
    public const int Version = 1;

    private const double MeaningWeight = 0.7;
    private const double SpellingWeight = 0.3;

    /// <summary>
    /// The product that Menlo gives an item by itself: the one that both searches put first, when the spelling is close.
    /// </summary>
    /// <param name="spelling">What the search by spelling found.</param>
    /// <param name="meaning">What the search by meaning found.</param>
    /// <param name="minSpellingScore">How close the spelling must be.</param>
    /// <returns>The product, or <see langword="null"/> when a member must say it.</returns>
    public static ProductId? Match(IReadOnlyCollection<ScoredProduct> spelling, IReadOnlyCollection<ScoredProduct> meaning, double minSpellingScore) =>
        First(spelling) is { } spelled && First(meaning) is { } meant && spelled.Id == meant.Id && spelled.Score >= minSpellingScore
            ? spelled.Id
            : null;

    /// <summary>
    /// The likely products of both searches together, the best first.
    /// </summary>
    /// <param name="spelling">What the search by spelling found.</param>
    /// <param name="meaning">What the search by meaning found: every product it can compare.</param>
    public static IReadOnlyList<ScoredProduct> Rank(IReadOnlyCollection<ScoredProduct> spelling, IReadOnlyCollection<ScoredProduct> meaning)
    {
        Dictionary<ProductId, double> spelled = spelling.ToDictionary(product => product.Id, product => product.Score);
        HashSet<ProductId> meant = [.. meaning.Select(product => product.Id)];

        // The meaning of a product that was added a moment ago isn't known yet, so its spelling counts alone
        return
        [
            .. meaning
                .Select(product => new ScoredProduct(product.Id, (MeaningWeight * product.Score) + (SpellingWeight * spelled.GetValueOrDefault(product.Id))))
                .Concat(spelling.Where(product => !meant.Contains(product.Id)))
                .OrderByDescending(product => product.Score)
        ];
    }

    // Of two that are equally alike, neither is first
    private static ScoredProduct? First(IReadOnlyCollection<ScoredProduct> found)
    {
        ScoredProduct[] best = [.. found.OrderByDescending(product => product.Score).Take(2)];

        return best switch
        {
            [] => null,
            [var one, var two] when one.Score.Equals(two.Score) => null,
            [var one, ..] => one
        };
    }
}

using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases;

/// <summary>
/// Finds the products that a text on a receipt is likely to be. A member decides which one it is.
/// </summary>
public interface IProductSearch
{
    /// <summary>
    /// Finds the likely products for a text.
    /// </summary>
    /// <param name="text">The text, as it was printed.</param>
    /// <param name="cancellationToken">A token to cancel the search.</param>
    /// <returns>At most ten products, each once, the best first. It is empty when nothing is like the text.</returns>
    Task<IReadOnlyList<LikelyProduct>> FindAsync(string text, CancellationToken cancellationToken);
}

/// <summary>
/// A product that a text is likely to be.
/// </summary>
/// <param name="Id">The product.</param>
/// <param name="Name">Its name.</param>
/// <param name="Group">The name of its group, or <see langword="null"/> for none.</param>
/// <param name="Score">How alike they are: more than 0, and 1 for the same.</param>
public sealed record LikelyProduct(ProductId Id, string Name, string? Group, double Score);

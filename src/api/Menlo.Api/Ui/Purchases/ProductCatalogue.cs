using Menlo.Application.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The products and groups that can be chosen while sorting.
/// </summary>
/// <param name="context">Where they are kept.</param>
public sealed class ProductCatalogue(IPurchaseContext context)
{
    /// <summary>
    /// Finds products with a text in their name: those that start with it first, then by name.
    /// </summary>
    /// <param name="text">The text, in any case. Empty finds every product.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <param name="except">A product that can't be chosen, or <see langword="null"/>.</param>
    public async Task<ProductResultsModel> SearchAsync(string text, CancellationToken cancellationToken, ProductId? except = null)
    {
        string lowered = text.ToLower();
        List<ProductResult> found = await context.Products
            .AsNoTracking()
            .Where(product => product.Name.ToLower().Contains(lowered) && (except == null || product.Id != except))
            .OrderByDescending(product => product.Name.ToLower().StartsWith(lowered))
            .ThenBy(product => product.Name.ToLower())
            .Take(ProductResultsModel.Most + 1)
            .LeftJoin(context.ProductGroups, product => product.GroupId, group => group.Id, (product, group) => new ProductResult(product.Id.ToString(), product.Name, group!.Name))
            .ToListAsync(cancellationToken);

        return ProductResultsModel.Of(text, found, except is null ? "There are no products yet. Go back and choose It's new." : "There is no other product yet.");
    }

    /// <summary>Reads the names of products. One that isn't there any more is left out.</summary>
    /// <param name="ids">The products.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        ProductId[] asked = [.. ids.Distinct().Select(id => new ProductId(id))];

        return asked.Length == 0
            ? new Dictionary<Guid, string>()
            : await context.Products
                .AsNoTracking()
                .Where(product => asked.Contains(product.Id))
                .ToDictionaryAsync(product => product.Id.Value, product => product.Name, cancellationToken);
    }

    /// <summary>Reads every group.</summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<IReadOnlyList<ProductGroup>> GroupsAsync(CancellationToken cancellationToken) =>
        await context.ProductGroups.AsNoTracking().ToListAsync(cancellationToken);
}

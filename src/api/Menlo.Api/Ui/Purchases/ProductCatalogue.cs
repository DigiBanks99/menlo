using Menlo.Application.Purchases;
using Menlo.Lib.Purchases.Entities;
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
    public async Task<ProductResultsModel> SearchAsync(string text, CancellationToken cancellationToken)
    {
        string lowered = text.ToLower();
        List<ProductResult> found = await context.Products
            .AsNoTracking()
            .Where(product => product.Name.ToLower().Contains(lowered))
            .OrderByDescending(product => product.Name.ToLower().StartsWith(lowered))
            .ThenBy(product => product.Name.ToLower())
            .Take(ProductResultsModel.Most + 1)
            .LeftJoin(context.ProductGroups, product => product.GroupId, group => group.Id, (product, group) => new ProductResult(product.Id.Value, product.Name, group!.Name))
            .ToListAsync(cancellationToken);

        return ProductResultsModel.Of(text, found);
    }

    /// <summary>Reads every group.</summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<IReadOnlyList<ProductGroup>> GroupsAsync(CancellationToken cancellationToken) =>
        await context.ProductGroups.AsNoTracking().ToListAsync(cancellationToken);
}

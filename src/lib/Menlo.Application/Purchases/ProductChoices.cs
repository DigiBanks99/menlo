using CSharpFunctionalExtensions;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// The product an answer comes down to, and what has to be added for it.
/// </summary>
/// <param name="Product">The product, or <see langword="null"/> when it isn't one.</param>
/// <param name="AddsProduct">Whether the product has to be added.</param>
/// <param name="NewGroup">The group that has to be added, or <see langword="null"/>.</param>
/// <param name="KnownGroup">The name of the group that was typed as new and exists already, or <see langword="null"/>.</param>
internal sealed record ProductChoice(Product? Product, bool AddsProduct = false, ProductGroup? NewGroup = null, string? KnownGroup = null)
{
    /// <summary>Gets the product and group that have to be added.</summary>
    public IEnumerable<object> Added
    {
        get
        {
            if (NewGroup is not null)
            {
                yield return NewGroup;
            }

            if (AddsProduct && Product is not null)
            {
                yield return Product;
            }
        }
    }
}

/// <summary>
/// Finds the products that members answer with. A product or group that one answer adds is there for the next one, so it is
/// added once.
/// </summary>
/// <param name="context">Where the products are.</param>
internal sealed class ProductChoices(IPurchaseContext context)
{
    private readonly Dictionary<string, Product> _products = [];
    private readonly Dictionary<string, ProductGroup> _groups = [];

    /// <summary>
    /// Finds the product of an answer.
    /// </summary>
    /// <param name="given">The answer.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>The choice, or why it is refused: the product or group isn't there any more, or a name can't be used.</returns>
    public async Task<Result<ProductChoice, PurchaseError>> OfAsync(GivenAnswer given, CancellationToken cancellationToken) => given switch
    {
        ProductId id => await context.Products.AsNoTracking().SingleOrDefaultAsync(product => product.Id == id, cancellationToken) is { } product
            ? new ProductChoice(product)
            : new ProductGoneError("product"),
        NewProduct named => await NameAsync(named, cancellationToken),
        NotAProduct => new ProductChoice(null)
    };

    private async Task<Result<ProductChoice, PurchaseError>> NameAsync(NewProduct named, CancellationToken cancellationToken)
    {
        Result<Product, PurchaseError> product = Product.Create(named.Name, named.GroupId);
        if (product.IsFailure)
        {
            return product.Error;
        }

        string name = product.Value.Name.ToLower();
        Product? existing = _products.GetValueOrDefault(name)
            ?? await context.Products.AsNoTracking().SingleOrDefaultAsync(existing => existing.Name.ToLower() == name, cancellationToken);
        if (existing is not null)
        {
            return new ProductChoice(existing);
        }

        if (string.IsNullOrWhiteSpace(named.NewGroup))
        {
            return named.GroupId is not { } picked || await context.ProductGroups.AnyAsync(group => group.Id == picked, cancellationToken)
                ? Adding(new ProductChoice(product.Value, AddsProduct: true))
                : new ProductGoneError("group");
        }

        Result<ProductGroup, PurchaseError> added = ProductGroup.Create(named.NewGroup);
        if (added.IsFailure)
        {
            return added.Error;
        }

        string groupName = added.Value.Name.ToLower();
        ProductGroup? known = _groups.GetValueOrDefault(groupName)
            ?? await context.ProductGroups.AsNoTracking().SingleOrDefaultAsync(group => group.Name.ToLower() == groupName, cancellationToken);

        return Adding(new ProductChoice(
            Product.Create(named.Name, known?.Id ?? added.Value.Id).Value,
            AddsProduct: true,
            NewGroup: known is null ? added.Value : null,
            KnownGroup: known?.Name));
    }

    private ProductChoice Adding(ProductChoice choice)
    {
        _products.Add(choice.Product!.Name.ToLower(), choice.Product);
        if (choice.NewGroup is { } group)
        {
            _groups.Add(group.Name.ToLower(), group);
        }

        return choice;
    }
}

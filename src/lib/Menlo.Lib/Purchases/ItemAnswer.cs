using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases;

/// <summary>
/// An item that is a product.
/// </summary>
/// <param name="Id">The product.</param>
/// <param name="Name">Its name.</param>
public sealed record SortedProduct(ProductId Id, string Name);

/// <summary>
/// An item that isn't a product, such as a tip, a delivery fee or rounding.
/// </summary>
public sealed record NotAProduct;

/// <summary>
/// What an item is.
/// </summary>
public union ItemAnswer(SortedProduct, NotAProduct)
{
    /// <summary>Gets what to call it.</summary>
    public string Name => this switch
    {
        SortedProduct product => product.Name,
        NotAProduct => "Not a product"
    };
}

/// <summary>
/// What a sorted item is, and who said so.
/// </summary>
/// <param name="Answer">What it is.</param>
/// <param name="Origin">Where that comes from.</param>
public sealed record SortedItem(ItemAnswer Answer, MatchOrigin Origin);

/// <summary>
/// A product that a member names while sorting an item.
/// </summary>
/// <param name="Name">The name they typed.</param>
/// <param name="GroupId">The group they picked, or <see langword="null"/>.</param>
/// <param name="NewGroup">The name of a group they typed, or <see langword="null"/>. It counts before a picked one.</param>
public sealed record NewProduct(string? Name, ProductGroupId? GroupId = null, string? NewGroup = null);

/// <summary>
/// What a member answers for an item: a product Menlo knows, a new one, or that it isn't a product.
/// </summary>
public union GivenAnswer(ProductId, NewProduct, NotAProduct);

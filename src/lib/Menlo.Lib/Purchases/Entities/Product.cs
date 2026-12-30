using CSharpFunctionalExtensions;
using Menlo.Lib.Common;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// What you'd write on a shopping list, whatever the brand, size or shop, such as Tomato jam.
/// </summary>
public sealed class Product : IAggregateRoot<ProductId>, IAuditable
{
    /// <summary>The longest name a product can have.</summary>
    public const int MaxNameLength = 100;

    private AuditInfo _audit;

    private Product(ProductId id, string name, ProductGroupId? groupId)
    {
        Id = id;
        Name = name;
        GroupId = groupId;
    }

    /// <summary>Gets the unique identifier.</summary>
    public ProductId Id { get; }

    /// <summary>
    /// Gets the name. It is unique among products, ignoring case; where products are stored checks that.
    /// </summary>
    public string Name { get; }

    /// <summary>Gets the group it is in, or <see langword="null"/> for none.</summary>
    public ProductGroupId? GroupId { get; }

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <summary>
    /// Makes a product.
    /// </summary>
    /// <param name="name">The name. Spaces around it are trimmed.</param>
    /// <param name="groupId">The group it is in, or <see langword="null"/> for none.</param>
    /// <returns>The product, or why it can't be made: its name is blank or too long.</returns>
    public static Result<Product, PurchaseError> Create(string? name, ProductGroupId? groupId) =>
        TextRule.TryTrim(name, MaxNameLength, out string? trimmed)
            ? new Product(ProductId.NewId(), trimmed, groupId)
            : new InvalidProductNameError();

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

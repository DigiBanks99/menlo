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
    public string Name { get; private set; }

    /// <summary>Gets the group it is in, or <see langword="null"/> for none.</summary>
    public ProductGroupId? GroupId { get; private set; }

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

    /// <summary>
    /// Gives it another name.
    /// </summary>
    /// <param name="name">The name. Spaces around it are trimmed.</param>
    /// <returns>Success, or that the name is blank or too long.</returns>
    public UnitResult<PurchaseError> Rename(string? name)
    {
        if (!TextRule.TryTrim(name, MaxNameLength, out string? trimmed))
        {
            return new InvalidProductNameError();
        }

        Name = trimmed;
        return UnitResult.Success<PurchaseError>();
    }

    /// <summary>
    /// Puts it in another group.
    /// </summary>
    /// <param name="groupId">The group.</param>
    /// <param name="spellings">The product's spellings. Taking back the answer that added the product leaves this group.</param>
    public void MoveTo(ProductGroupId groupId, IEnumerable<Spelling> spellings)
    {
        GroupId = groupId;
        foreach (Spelling spelling in spellings.Where(spelling => spelling.ProductId == Id))
        {
            spelling.ForgetAddedGroup();
        }
    }

    /// <summary>
    /// Gives everything this product has to another one, which keeps its name and group. This one has nothing left after
    /// it and can be deleted.
    /// </summary>
    /// <param name="other">The product that stays.</param>
    /// <param name="spellings">This product's spellings.</param>
    /// <param name="matches">What this product's items are, those that were moved by hand included.</param>
    /// <returns>Success, or that the other one is this product.</returns>
    public UnitResult<PurchaseError> JoinInto(Product other, IEnumerable<Spelling> spellings, IEnumerable<ItemMatch> matches)
    {
        if (other.Id == Id)
        {
            return new JoinedWithItselfError();
        }

        foreach (Spelling spelling in spellings.Where(spelling => spelling.ProductId == Id))
        {
            spelling.GoAlongTo(other.Id);
        }

        foreach (ItemMatch match in matches.Where(match => match.ProductId == Id))
        {
            match.GoAlongTo(other.Id);
        }

        return UnitResult.Success<PurchaseError>();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

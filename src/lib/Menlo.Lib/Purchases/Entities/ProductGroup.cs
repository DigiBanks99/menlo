using CSharpFunctionalExtensions;
using Menlo.Lib.Common;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// A group of products, such as Vegetables. Menlo starts with 22 of them, and a member can add more.
/// </summary>
public sealed class ProductGroup : IAggregateRoot<ProductGroupId>, IAuditable
{
    /// <summary>The longest name a group can have.</summary>
    public const int MaxNameLength = 100;

    private AuditInfo _audit;

    private ProductGroup(ProductGroupId id, string name)
    {
        Id = id;
        Name = name;
    }

    /// <summary>Gets the unique identifier.</summary>
    public ProductGroupId Id { get; }

    /// <summary>
    /// Gets the name. It is unique among groups, ignoring case; where groups are stored checks that.
    /// </summary>
    public string Name { get; private set; }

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
    /// Makes a group.
    /// </summary>
    /// <param name="name">The name. Spaces around it are trimmed.</param>
    /// <returns>The group, or why it can't be made: its name is blank or too long.</returns>
    public static Result<ProductGroup, PurchaseError> Create(string? name) =>
        TextRule.TryTrim(name, MaxNameLength, out string? trimmed)
            ? new ProductGroup(ProductGroupId.NewId(), trimmed)
            : new InvalidProductGroupNameError();

    /// <summary>
    /// Gives it another name.
    /// </summary>
    /// <param name="name">The name. Spaces around it are trimmed.</param>
    /// <returns>Success, or that the name is blank or too long.</returns>
    public UnitResult<PurchaseError> Rename(string? name)
    {
        if (!TextRule.TryTrim(name, MaxNameLength, out string? trimmed))
        {
            return new InvalidProductGroupNameError();
        }

        Name = trimmed;
        return UnitResult.Success<PurchaseError>();
    }

    /// <summary>
    /// Puts every product of this group in another one. This one is empty after it and can be deleted.
    /// </summary>
    /// <param name="other">The group that stays.</param>
    /// <param name="products">This group's products.</param>
    /// <param name="spellings">The spellings of those products.</param>
    /// <returns>Success, or that the other one is this group.</returns>
    public UnitResult<PurchaseError> JoinInto(ProductGroup other, IEnumerable<Product> products, IReadOnlyCollection<Spelling> spellings)
    {
        if (other.Id == Id)
        {
            return new JoinedWithItselfError();
        }

        foreach (Product product in products.Where(product => product.GroupId == Id))
        {
            product.MoveTo(other.Id, spellings);
        }

        return UnitResult.Success<PurchaseError>();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

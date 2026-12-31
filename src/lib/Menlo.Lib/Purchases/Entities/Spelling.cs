using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// What a member said a text at a shop is: a product, or not a product. There is one for each text at a shop, and its audit
/// information says who answered and when. Taking the answer back deletes it.
/// </summary>
public sealed class Spelling : IAggregateRoot<SpellingId>, IAuditable
{
    private AuditInfo _audit;

    private Spelling(SpellingId id, MerchantKey shopKey, SpellingText text, ProductId? productId, bool addedProduct, bool addedGroup)
    {
        Id = id;
        ShopKey = shopKey;
        Text = text;
        ComparedText = ValueObjects.ComparedText.Of(text);
        ProductId = productId;
        AddedProduct = addedProduct;
        AddedGroup = addedGroup;
    }

    /// <summary>Gets the unique identifier.</summary>
    public SpellingId Id { get; }

    /// <summary>Gets what tells the shop from another. It is empty when the shop isn't known.</summary>
    public MerchantKey ShopKey { get; }

    /// <summary>Gets the text without its size.</summary>
    public SpellingText Text { get; }

    /// <summary>Gets what is compared with another text to find likely products.</summary>
    public string ComparedText { get; }

    /// <summary>Gets the product, or <see langword="null"/> when the text isn't a product.</summary>
    public ProductId? ProductId { get; }

    /// <summary>Gets whether the product was added with this answer, so taking the answer back can remove it.</summary>
    public bool AddedProduct { get; }

    /// <summary>Gets whether the product's group was added with this answer, so taking the answer back can remove it.</summary>
    public bool AddedGroup { get; }

    /// <summary>Gets what the answer counts for.</summary>
    public SpellingKey Key => new(ShopKey, Text);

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
    /// Remembers an answer.
    /// </summary>
    /// <param name="key">The text and the shop.</param>
    /// <param name="productId">The product, or <see langword="null"/> when it isn't one.</param>
    /// <param name="addedProduct">Whether the product was added with the answer.</param>
    /// <param name="addedGroup">Whether the product's group was added with the answer.</param>
    public static Spelling Of(SpellingKey key, ProductId? productId, bool addedProduct = false, bool addedGroup = false) =>
        new(SpellingId.NewId(), key.Shop, key.Text, productId, addedProduct, addedGroup);

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

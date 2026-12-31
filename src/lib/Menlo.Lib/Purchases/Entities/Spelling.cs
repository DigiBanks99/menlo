using CSharpFunctionalExtensions;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.Errors;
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
    public ProductId? ProductId { get; private set; }

    /// <summary>Gets whether the product was added with this answer, so taking the answer back can remove it.</summary>
    public bool AddedProduct { get; private set; }

    /// <summary>Gets whether the product's group was added with this answer, so taking the answer back can remove it.</summary>
    public bool AddedGroup { get; private set; }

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

    /// <summary>
    /// Moves the text to another product, with the items that follow it. An item that was moved by hand stays where it is.
    /// </summary>
    /// <param name="productId">The product.</param>
    /// <param name="matches">What items are. Those that don't follow this spelling are left alone.</param>
    /// <returns>How many items went along, or that the text is there already.</returns>
    public Result<int, PurchaseError> MoveTo(ProductId productId, IEnumerable<ItemMatch> matches)
    {
        if (productId == ProductId)
        {
            return new AlreadyThereError();
        }

        ItemMatch[] following = [.. matches.Where(match => match.SpellingId == Id)];
        foreach (ItemMatch match in following)
        {
            match.GoAlongTo(productId);
        }

        GoAlongTo(productId);
        return following.Length;
    }

    /// <summary>
    /// Takes the text along to another product. That product and its group didn't come with this answer, so taking the
    /// answer back leaves them.
    /// </summary>
    /// <param name="productId">The product.</param>
    internal void GoAlongTo(ProductId productId)
    {
        ProductId = productId;
        AddedProduct = false;
        AddedGroup = false;
    }

    /// <summary>
    /// Forgets that the group was added with this answer, because the product is in another group now.
    /// </summary>
    internal void ForgetAddedGroup() => AddedGroup = false;

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

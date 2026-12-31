using CSharpFunctionalExtensions;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// Two products that were joined.
/// </summary>
/// <param name="Gone">The name of the one that is gone.</param>
/// <param name="Stays">The name of the one that has everything now.</param>
public sealed record JoinedProducts(string Gone, string Stays);

/// <summary>
/// A text that was moved to another product.
/// </summary>
/// <param name="Text">The text.</param>
/// <param name="From">The product it was, or <see langword="null"/> when it wasn't one.</param>
/// <param name="To">The name of the product it is now.</param>
/// <param name="Items">How many items went along.</param>
public sealed record MovedSpelling(string Text, ProductId? From, string To, int Items);

/// <summary>
/// An item that was moved by hand.
/// </summary>
/// <param name="From">The product it was, or <see langword="null"/> when it wasn't one.</param>
/// <param name="To">What it is now.</param>
public sealed record MovedItem(ProductId? From, ItemAnswer To);

/// <summary>
/// Corrects products: their names and groups, two that are the same, and texts and items that belong to another one.
/// </summary>
/// <param name="context">Where the products are.</param>
public sealed class ProductCorrections(IPurchaseContext context)
{
    /// <summary>
    /// Gives a product another name.
    /// </summary>
    /// <param name="id">The product.</param>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>The name as it is saved, or why it is refused: the product is gone, the name can't be used, or another
    /// product has it.</returns>
    public async Task<Result<string, PurchaseError>> RenameAsync(ProductId id, string? name, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (await FindAsync(id, cancellationToken) is not { } product)
            {
                return new ItemChangedError();
            }

            UnitResult<PurchaseError> renamed = product.Rename(name);
            if (renamed.IsFailure)
            {
                return renamed.Error;
            }

            string lowered = product.Name.ToLower();
            if (await context.Products.AsNoTracking().SingleOrDefaultAsync(other => other.Name.ToLower() == lowered && other.Id != id, cancellationToken) is { } other)
            {
                context.LetGo([product]);
                return new ProductNameTakenError(other.Id, other.Name);
            }

            if (await context.TrySaveAsync([product], attempt, cancellationToken))
            {
                return product.Name;
            }
        }
    }

    /// <summary>
    /// Puts a product in another group.
    /// </summary>
    /// <param name="id">The product.</param>
    /// <param name="groupId">The group.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>The group's name, or that the product or the group is gone.</returns>
    public async Task<Result<string, PurchaseError>> ChangeGroupAsync(ProductId id, ProductGroupId groupId, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (await FindAsync(id, cancellationToken) is not { } product)
            {
                return new ItemChangedError();
            }

            if (await context.ProductGroups.AsNoTracking().SingleOrDefaultAsync(group => group.Id == groupId, cancellationToken) is not { } group)
            {
                return new ProductGoneError("group");
            }

            List<Spelling> spellings = await context.Spellings.Where(spelling => spelling.ProductId == id && spelling.AddedGroup).ToListAsync(cancellationToken);
            product.MoveTo(groupId, spellings);

            if (await context.TrySaveAsync([product, .. spellings], attempt, cancellationToken))
            {
                return group.Name;
            }
        }
    }

    /// <summary>
    /// Joins a product into another one. All of its items and spellings go to the other one, and it is gone.
    /// </summary>
    /// <param name="id">The product that goes.</param>
    /// <param name="otherId">The product that stays, with its name and group.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>What was joined, or why it is refused: one of them is gone, or they are the same.</returns>
    public async Task<Result<JoinedProducts, PurchaseError>> JoinAsync(ProductId id, ProductId otherId, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (await FindAsync(id, cancellationToken) is not { } product)
            {
                return new ItemChangedError();
            }

            if (await FindAsync(otherId, cancellationToken) is not { } other)
            {
                return new ProductGoneError("product");
            }

            List<Spelling> spellings = await context.Spellings.Where(spelling => spelling.ProductId == id).ToListAsync(cancellationToken);
            List<ItemMatch> matches = await context.ItemMatches.Where(match => match.ProductId == id).ToListAsync(cancellationToken);
            UnitResult<PurchaseError> joined = product.JoinInto(other, spellings, matches);
            if (joined.IsFailure)
            {
                return joined.Error;
            }

            context.Products.Remove(product);
            if (await context.TrySaveAsync([product, other, .. spellings, .. matches], attempt, cancellationToken))
            {
                return new JoinedProducts(product.Name, other.Name);
            }
        }
    }

    /// <summary>
    /// Moves a text to another product, with the items that follow it. The items that were moved by hand stay.
    /// </summary>
    /// <param name="id">The spelling.</param>
    /// <param name="productId">The product.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>What was moved, or why it is refused: the text or the product is gone, or the text is there already.</returns>
    public async Task<Result<MovedSpelling, PurchaseError>> MoveSpellingAsync(SpellingId id, ProductId productId, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (await context.Spellings.SingleOrDefaultAsync(spelling => spelling.Id == id, cancellationToken) is not { } spelling)
            {
                return new ItemChangedError();
            }

            if (await context.Products.AsNoTracking().SingleOrDefaultAsync(product => product.Id == productId, cancellationToken) is not { } product)
            {
                return new ProductGoneError("product");
            }

            ProductId? from = spelling.ProductId;
            List<ItemMatch> matches = await context.ItemMatches.Where(match => match.SpellingId == id).ToListAsync(cancellationToken);
            Result<int, PurchaseError> moved = spelling.MoveTo(productId, matches);
            if (moved.IsFailure)
            {
                return moved.Error;
            }

            if (await context.TrySaveAsync([spelling, .. matches], attempt, cancellationToken))
            {
                return new MovedSpelling(spelling.Text.Value, from, product.Name, moved.Value);
            }
        }
    }

    /// <summary>
    /// Moves one sorted item to another product, or to none. No spelling changes.
    /// </summary>
    /// <param name="id">The item.</param>
    /// <param name="productId">The product, or <see langword="null"/> when the item isn't one.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>What was moved, or why it is refused: the item is gone or unsorted, the product is gone, or the item is there
    /// already.</returns>
    public async Task<Result<MovedItem, PurchaseError>> MoveItemAsync(PurchasedItemId id, ProductId? productId, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (await context.ItemMatches.SingleOrDefaultAsync(match => match.PurchaseId == id.PurchaseId && match.Position == id.Position, cancellationToken) is not { } match)
            {
                return new ItemChangedError();
            }

            Product? product = null;
            if (productId is { } asked)
            {
                product = await context.Products.AsNoTracking().SingleOrDefaultAsync(product => product.Id == asked, cancellationToken);
                if (product is null)
                {
                    return new ProductGoneError("product");
                }
            }

            ProductId? from = match.ProductId;
            UnitResult<PurchaseError> moved = match.MoveByHand(productId);
            if (moved.IsFailure)
            {
                return moved.Error;
            }

            if (await context.TrySaveAsync([match], attempt, cancellationToken))
            {
                return new MovedItem(from, ItemSorting.AnswerOf(product));
            }
        }
    }

    private Task<Product?> FindAsync(ProductId id, CancellationToken cancellationToken) =>
        context.Products.SingleOrDefaultAsync(product => product.Id == id, cancellationToken);
}

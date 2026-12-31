using CSharpFunctionalExtensions;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// An answer that was saved.
/// </summary>
/// <param name="SpellingId">The spelling that remembers it, which taking it back asks for.</param>
/// <param name="Answer">What the items are.</param>
/// <param name="Items">How many items it sorted.</param>
/// <param name="KnownProduct">Whether a product that was typed as new existed already.</param>
/// <param name="KnownGroup">The name of the group that was typed as new and existed already, or <see langword="null"/>.</param>
public sealed record SavedAnswer(SpellingId SpellingId, ItemAnswer Answer, int Items, bool KnownProduct, string? KnownGroup);

/// <summary>
/// Sorts purchased items into products: what there is to sort, the members' answers, and the items whose text is known.
/// </summary>
/// <param name="context">Where the purchases and products are.</param>
/// <param name="time">The clock.</param>
public sealed class ItemSorting(IPurchaseContext context, TimeProvider time)
{
    /// <summary>
    /// Lists what there is to sort. An item whose text is known isn't listed, also when its match isn't saved yet.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<IReadOnlyList<UnsortedItem>> ListAsync(CancellationToken cancellationToken)
    {
        List<UnmatchedItem> items = await OpenAsync(andFound: false, cancellationToken);
        if (items.Count == 0)
        {
            return [];
        }

        Dictionary<SpellingKey, Spelling> known = await KnownAsync(items, cancellationToken);
        Dictionary<SpellingKey, DateTimeOffset> putOff = await context.PutOffTexts
            .AsNoTracking()
            .ToDictionaryAsync(text => new SpellingKey(text.ShopKey, text.Text), text => text.PutOffAt, cancellationToken);

        return UnsortedItem.ListOf(items.Where(item => !known.ContainsKey(item.Key)), putOff);
    }

    /// <summary>
    /// Saves what an item is, for every unsorted item with the same text at the same shop. The answer is remembered for the
    /// items to come. An item that the searches found counts as unsorted here, because a member knows better.
    /// </summary>
    /// <param name="id">The item.</param>
    /// <param name="given">The answer.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>What was saved, or why it is refused: the item is sorted already or gone, a product or group isn't there any
    /// more, or a name can't be used.</returns>
    public async Task<Result<SavedAnswer, PurchaseError>> AnswerAsync(PurchasedItemId id, GivenAnswer given, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            List<UnmatchedItem> open = await OpenAsync(andFound: true, cancellationToken);
            if (open.Find(item => item.Id == id) is not { } asked)
            {
                return await AnswerOfAsync(id, cancellationToken) is { } answer ? new AlreadySortedError(answer) : new ItemChangedError();
            }

            if ((await KnownAsync([asked], cancellationToken)).TryGetValue(asked.Key, out Spelling? known))
            {
                return new AlreadySortedError(AnswerOf(await ProductAsync(known.ProductId, cancellationToken)));
            }

            Result<Choice, PurchaseError> chosen = await ChooseAsync(given, cancellationToken);
            if (chosen.IsFailure)
            {
                return chosen.Error;
            }

            Choice choice = chosen.Value;
            Spelling spelling = Spelling.Of(asked.Key, choice.Product?.Id, choice.AddsProduct, choice.NewGroup is not null);
            List<object> added = [spelling];
            if (choice is { AddsProduct: true, Product: { } product })
            {
                added.Add(product);
            }

            if (choice.NewGroup is { } group)
            {
                added.Add(group);
            }

            foreach (object entity in added)
            {
                context.Entry(entity).State = EntityState.Added;
            }

            IReadOnlyList<ItemMatch> matches = await FollowAsync(open.Where(item => item.Key == asked.Key), _ => spelling, MatchOrigin.Answer, cancellationToken);
            if (await context.TrySaveAsync([.. added, .. matches], attempt, cancellationToken))
            {
                return new SavedAnswer(
                    spelling.Id,
                    AnswerOf(choice.Product),
                    matches.Count,
                    given is NewProduct && !choice.AddsProduct,
                    choice.KnownGroup);
            }
        }
    }

    /// <summary>
    /// Takes an answer back: the items that follow it are unsorted again. A product or group that was added with it goes
    /// too, when nothing else uses it. An item that only the searches gave that product is unsorted again as well.
    /// </summary>
    /// <param name="id">One of the items it sorted.</param>
    /// <param name="spellingId">The spelling that remembers the answer.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>Success, or that the item doesn't follow that answer any more.</returns>
    public async Task<UnitResult<PurchaseError>> UndoAsync(PurchasedItemId id, SpellingId spellingId, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            Spelling? spelling = await context.Spellings
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    spelling => spelling.Id == spellingId
                                && context.ItemMatches.Any(match => match.PurchaseId == id.PurchaseId && match.Position == id.Position && match.SpellingId == spelling.Id),
                    cancellationToken);
            if (spelling is null)
            {
                return UnitResult.Failure<PurchaseError>(new ItemChangedError());
            }

            List<object> removed = [spelling, .. await AddedWithAsync(spelling, cancellationToken)];
            foreach (object entity in removed)
            {
                context.Entry(entity).State = EntityState.Deleted;
            }

            if (await context.TrySaveAsync(removed, attempt, cancellationToken))
            {
                return UnitResult.Success<PurchaseError>();
            }
        }
    }

    /// <summary>
    /// Puts an item behind all others, for everyone, with every item that has the same text at the same shop.
    /// </summary>
    /// <param name="id">The item.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>Success, or that the item is sorted already or gone.</returns>
    public async Task<UnitResult<PurchaseError>> PutOffAsync(PurchasedItemId id, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if ((await ListAsync(cancellationToken)).FirstOrDefault(item => item.Items.Contains(id)) is not { } asked)
            {
                return UnitResult.Failure<PurchaseError>(
                    await AnswerOfAsync(id, cancellationToken) is { } answer ? new AlreadySortedError(answer) : new ItemChangedError());
            }

            (MerchantKey shop, SpellingText text) = asked.Key;
            PutOffText? putOff = await context.PutOffTexts.SingleOrDefaultAsync(putOff => putOff.ShopKey == shop && putOff.Text == text, cancellationToken);
            if (putOff is null)
            {
                putOff = PutOffText.Of(asked.Key, time.GetUtcNow());
                context.PutOffTexts.Add(putOff);
            }
            else
            {
                putOff.PutOffAgain(time.GetUtcNow());
            }

            if (await context.TrySaveAsync([putOff], attempt, cancellationToken))
            {
                return UnitResult.Success<PurchaseError>();
            }
        }
    }

    /// <summary>
    /// Gives every item whose text is known at its shop the answer of that spelling, oldest first, when it is unsorted or was
    /// found by the searches.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>How many items were matched.</returns>
    public async Task<int> MatchKnownAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            List<UnmatchedItem> items = await OpenAsync(andFound: true, cancellationToken);
            Dictionary<SpellingKey, Spelling> known = await KnownAsync(items, cancellationToken);
            IReadOnlyList<ItemMatch> matches = await FollowAsync(
                items.Where(item => known.ContainsKey(item.Key)).OrderBy(item => item.KeptAt),
                item => known[item.Key],
                MatchOrigin.KnownSpelling,
                cancellationToken);
            if (matches.Count == 0 || await context.TrySaveAsync(matches, attempt, cancellationToken))
            {
                return matches.Count;
            }
        }
    }

    /// <summary>What an item with a product, or with none, is.</summary>
    /// <param name="product">The product of its match.</param>
    internal static ItemAnswer AnswerOf(Product? product) =>
        product is null ? new NotAProduct() : new SortedProduct(product.Id, product.Name);

    /// <summary>Reads the items that no member and no spelling sorted.</summary>
    /// <param name="andFound">Whether the items that the searches found count too.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    internal Task<List<UnmatchedItem>> OpenAsync(bool andFound, CancellationToken cancellationToken) =>
    (
        from purchase in context.Purchases.AsNoTracking()
        from item in purchase.Items
        where item.Text != null && !context.ItemMatches.Any(match => match.PurchaseId == item.PurchaseId && match.Position == item.Position && (!andFound || match.Origin != MatchOrigin.Searches))
        select new UnmatchedItem(
            new PurchasedItemId(item.PurchaseId, item.Position),
            purchase.Shop,
            purchase.ShopKey,
            purchase.Date,
            purchase.AuditInfo.CreatedAt,
            item.Text!,
            item.Size,
            item.Price)
    ).ToListAsync(cancellationToken);

    /// <summary>Reads the spellings of some items.</summary>
    /// <param name="items">The items.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    internal async Task<Dictionary<SpellingKey, Spelling>> KnownAsync(IReadOnlyCollection<UnmatchedItem> items, CancellationToken cancellationToken)
    {
        MerchantKey[] shops = [.. items.Select(item => item.Key.Shop).Distinct()];
        SpellingText[] texts = [.. items.Select(item => item.Key.Text).Distinct()];

        // Shops and texts are asked for apart, so a text of another shop can come along
        return await context.Spellings
            .AsNoTracking()
            .Where(spelling => shops.Contains(spelling.ShopKey) && texts.Contains(spelling.Text))
            .ToDictionaryAsync(spelling => spelling.Key, cancellationToken);
    }

    // Gives items the answer of their spelling, those that the searches found included. It isn't saved yet
    private async Task<IReadOnlyList<ItemMatch>> FollowAsync(
        IEnumerable<UnmatchedItem> items,
        Func<UnmatchedItem, Spelling> spellingOf,
        MatchOrigin origin,
        CancellationToken cancellationToken)
    {
        UnmatchedItem[] followers = [.. items];
        PurchaseId[] purchases = [.. followers.Select(item => item.Id.PurchaseId).Distinct()];
        Dictionary<PurchasedItemId, ItemMatch> found = await context.ItemMatches
            .Where(match => match.Origin == MatchOrigin.Searches && purchases.Contains(match.PurchaseId))
            .ToDictionaryAsync(match => new PurchasedItemId(match.PurchaseId, match.Position), cancellationToken);

        List<ItemMatch> matches = [];
        foreach (UnmatchedItem item in followers)
        {
            if (found.Remove(item.Id, out ItemMatch? match))
            {
                match.Follow(spellingOf(item), origin);
            }
            else
            {
                match = ItemMatch.Of(item.Id, spellingOf(item), origin);
                context.ItemMatches.Add(match);
            }

            matches.Add(match);
        }

        context.LetGo(found.Values);
        return matches;
    }

    private async Task<ItemAnswer?> AnswerOfAsync(PurchasedItemId id, CancellationToken cancellationToken)
    {
        ItemMatch? match = await context.ItemMatches
            .AsNoTracking()
            .SingleOrDefaultAsync(match => match.PurchaseId == id.PurchaseId && match.Position == id.Position, cancellationToken);

        return match is null ? default(ItemAnswer?) : AnswerOf(await ProductAsync(match.ProductId, cancellationToken));
    }

    private async Task<Product?> ProductAsync(ProductId? id, CancellationToken cancellationToken) =>
        id is { } productId ? await context.Products.AsNoTracking().SingleOrDefaultAsync(product => product.Id == productId, cancellationToken) : null;

    private async Task<Result<Choice, PurchaseError>> ChooseAsync(GivenAnswer given, CancellationToken cancellationToken) => given switch
    {
        ProductId id => await ProductAsync(id, cancellationToken) is { } product ? new Choice(product) : new ProductGoneError("product"),
        NewProduct named => await NameAsync(named, cancellationToken),
        NotAProduct => new Choice(null)
    };

    private async Task<Result<Choice, PurchaseError>> NameAsync(NewProduct named, CancellationToken cancellationToken)
    {
        Result<Product, PurchaseError> product = Product.Create(named.Name, named.GroupId);
        if (product.IsFailure)
        {
            return product.Error;
        }

        string name = product.Value.Name.ToLower();
        if (await context.Products.AsNoTracking().SingleOrDefaultAsync(existing => existing.Name.ToLower() == name, cancellationToken) is { } existing)
        {
            return new Choice(existing);
        }

        if (string.IsNullOrWhiteSpace(named.NewGroup))
        {
            return named.GroupId is not { } picked || await context.ProductGroups.AnyAsync(group => group.Id == picked, cancellationToken)
                ? new Choice(product.Value, AddsProduct: true)
                : new ProductGoneError("group");
        }

        Result<ProductGroup, PurchaseError> added = ProductGroup.Create(named.NewGroup);
        if (added.IsFailure)
        {
            return added.Error;
        }

        string groupName = added.Value.Name.ToLower();
        ProductGroup? known = await context.ProductGroups.AsNoTracking().SingleOrDefaultAsync(group => group.Name.ToLower() == groupName, cancellationToken);

        return new Choice(
            Product.Create(named.Name, known?.Id ?? added.Value.Id).Value,
            AddsProduct: true,
            NewGroup: known is null ? added.Value : null,
            KnownGroup: known?.Name);
    }

    // The product and group that came with an answer and that nothing else uses, and what the searches matched with it
    private async Task<IReadOnlyList<object>> AddedWithAsync(Spelling spelling, CancellationToken cancellationToken)
    {
        if (!spelling.AddedProduct || await ProductAsync(spelling.ProductId, cancellationToken) is not { } product)
        {
            return [];
        }

        if (await context.Spellings.AnyAsync(other => other.ProductId == product.Id && other.Id != spelling.Id, cancellationToken)
            || await context.ItemMatches.AnyAsync(match => match.ProductId == product.Id && match.SpellingId != spelling.Id && match.Origin != MatchOrigin.Searches, cancellationToken))
        {
            return [];
        }

        List<ItemMatch> found = await context.ItemMatches
            .Where(match => match.ProductId == product.Id && match.Origin == MatchOrigin.Searches)
            .ToListAsync(cancellationToken);
        if (!spelling.AddedGroup
            || product.GroupId is not { } groupId
            || await context.Products.AnyAsync(other => other.GroupId == groupId && other.Id != product.Id, cancellationToken)
            || await context.ProductGroups.AsNoTracking().SingleOrDefaultAsync(group => group.Id == groupId, cancellationToken) is not { } group)
        {
            return [.. found, product];
        }

        return [.. found, product, group];
    }

    /// <summary>The product an answer comes down to, and what has to be added for it.</summary>
    private sealed record Choice(Product? Product, bool AddsProduct = false, ProductGroup? NewGroup = null, string? KnownGroup = null);
}

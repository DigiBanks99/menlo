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
        List<UnmatchedItem> items = await UnmatchedAsync(cancellationToken);
        if (items.Count == 0)
        {
            return [];
        }

        Dictionary<SpellingKey, Spelling> known = await KnownAsync(items.Select(item => item.Key), cancellationToken);
        Dictionary<SpellingKey, DateTimeOffset> putOff = await context.PutOffTexts
            .AsNoTracking()
            .ToDictionaryAsync(text => new SpellingKey(text.ShopKey, text.Text), text => text.PutOffAt, cancellationToken);

        return UnsortedItem.ListOf(items.Where(item => !known.ContainsKey(item.Key)), putOff);
    }

    /// <summary>
    /// Saves what an item is, for every unsorted item with the same text at the same shop. The answer is remembered for the
    /// items to come.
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
            List<UnmatchedItem> unmatched = await UnmatchedAsync(cancellationToken);
            if (unmatched.Find(item => item.Id == id) is not { } asked)
            {
                return await AnswerOfAsync(id, cancellationToken) is { } answer ? new AlreadySortedError(answer) : new ItemChangedError();
            }

            if ((await KnownAsync([asked.Key], cancellationToken)).TryGetValue(asked.Key, out Spelling? known))
            {
                return new AlreadySortedError(AnswerOf(await ProductAsync(known.ProductId, cancellationToken)));
            }

            Result<ProductChoice, PurchaseError> chosen = await new ProductChoices(context).OfAsync(given, cancellationToken);
            if (chosen.IsFailure)
            {
                return chosen.Error;
            }

            ProductChoice choice = chosen.Value;
            Spelling spelling = Spelling.Of(asked.Key, choice.Product?.Id, choice.AddsProduct, choice.NewGroup is not null);
            ItemMatch[] matches =
            [
                .. unmatched
                    .Where(item => item.Key == asked.Key)
                    .Select(item => ItemMatch.Of(item.Id, spelling, MatchOrigin.Answer))
            ];

            object[] added = [spelling, .. matches, .. choice.Added];
            foreach (object entity in added)
            {
                context.Entry(entity).State = EntityState.Added;
            }

            if (await context.TrySaveAsync(added, attempt, cancellationToken))
            {
                return new SavedAnswer(
                    spelling.Id,
                    AnswerOf(choice.Product),
                    matches.Length,
                    given is NewProduct && !choice.AddsProduct,
                    choice.KnownGroup);
            }
        }
    }

    /// <summary>
    /// Takes an answer back: the items that follow it are unsorted again. A product or group that was added with it goes
    /// too, when nothing else uses it.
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
    /// Gives every unsorted item whose text is known at its shop the answer of that spelling, oldest first.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>How many items were matched.</returns>
    public async Task<int> MatchKnownAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            List<UnmatchedItem> items = await UnmatchedAsync(cancellationToken);
            Dictionary<SpellingKey, Spelling> known = await KnownAsync(items.Select(item => item.Key), cancellationToken);
            ItemMatch[] matches =
            [
                .. items
                    .Where(item => known.ContainsKey(item.Key))
                    .OrderBy(item => item.KeptAt)
                    .Select(item => ItemMatch.Of(item.Id, known[item.Key], MatchOrigin.KnownSpelling))
            ];
            if (matches.Length == 0)
            {
                return 0;
            }

            context.ItemMatches.AddRange(matches);
            if (await context.TrySaveAsync(matches, attempt, cancellationToken))
            {
                return matches.Length;
            }
        }
    }

    /// <summary>
    /// Works out what has to be added for the answers that come with a purchase. The first answer for a text that isn't known
    /// adds its spelling, and sorts every unsorted item with it. An answer that differs from its text's spelling is set by hand.
    /// Nothing is saved.
    /// </summary>
    /// <param name="purchase">The purchase, which isn't saved yet.</param>
    /// <param name="given">The answer for each of its items, or <see langword="null"/> for none.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>The spellings, matches, products and groups to add, or why an answer is refused: a product or group isn't
    /// there any more, or a name can't be used.</returns>
    internal async Task<Result<IReadOnlyList<object>, PurchaseError>> AnswersWithAsync(
        Purchase purchase,
        IReadOnlyList<GivenAnswer?> given,
        CancellationToken cancellationToken)
    {
        if (given.All(answer => answer is null))
        {
            return Result.Success<IReadOnlyList<object>, PurchaseError>([]);
        }

        (PurchasedItemId Id, SpellingKey? Key)[] items =
        [
            .. purchase.Items.Select(item => (
                new PurchasedItemId(purchase.Id, item.Position),
                item.Text is { } text ? SpellingKey.Of(purchase.ShopKey, text) : null))
        ];
        Dictionary<SpellingKey, Spelling> known = await KnownAsync(items.Select(item => item.Key).OfType<SpellingKey>(), cancellationToken);
        Dictionary<SpellingKey, Spelling> added = [];
        ProductChoices choices = new(context);
        ProductChoice?[] chosen = new ProductChoice?[items.Length];
        for (int index = 0; index < items.Length; index++)
        {
            if (given[index] is not { } answer)
            {
                continue;
            }

            Result<ProductChoice, PurchaseError> choice = await choices.OfAsync(answer, cancellationToken);
            if (choice.IsFailure)
            {
                return choice.Error;
            }

            chosen[index] = choice.Value;
            if (items[index].Key is { } key && !known.ContainsKey(key) && !added.ContainsKey(key))
            {
                added.Add(key, Spelling.Of(key, choice.Value.Product?.Id, choice.Value.AddsProduct, choice.Value.NewGroup is not null));
            }
        }

        List<UnmatchedItem> older = await UnmatchedAsync(cancellationToken);

        return Result.Success<IReadOnlyList<object>, PurchaseError>(
        [
            .. chosen.OfType<ProductChoice>().SelectMany(choice => choice.Added),
            .. added.Values,
            .. items.Select((item, index) => MatchOf(item.Id, item.Key, chosen[index])).OfType<ItemMatch>(),
            .. older.Where(item => added.ContainsKey(item.Key)).Select(item => ItemMatch.Of(item.Id, added[item.Key], MatchOrigin.Answer))
        ]);

        // An item without an answer whose text was known before is left to the matching in the background
        ItemMatch? MatchOf(PurchasedItemId id, SpellingKey? key, ProductChoice? choice)
        {
            Spelling? fresh = key is null ? null : added.GetValueOrDefault(key);
            if (choice is null)
            {
                return fresh is null ? null : ItemMatch.Of(id, fresh, MatchOrigin.Answer);
            }

            Spelling? spelling = fresh ?? (key is null ? null : known.GetValueOrDefault(key));

            return spelling is not null && spelling.ProductId == choice.Product?.Id
                ? ItemMatch.Of(id, spelling, fresh is null ? MatchOrigin.KnownSpelling : MatchOrigin.Answer)
                : ItemMatch.ByHand(id, choice.Product?.Id);
        }
    }

    /// <summary>
    /// Reads what texts are known as.
    /// </summary>
    /// <param name="keys">The texts, each at its shop.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    internal async Task<IReadOnlyDictionary<SpellingKey, ItemAnswer>> AnswersOfAsync(IEnumerable<SpellingKey> keys, CancellationToken cancellationToken)
    {
        Dictionary<SpellingKey, Spelling> known = await KnownAsync(keys, cancellationToken);
        ProductId?[] ids = [.. known.Values.Select(spelling => spelling.ProductId).Where(id => id is not null).Distinct()];
        Dictionary<ProductId, Product> products = await context.Products
            .AsNoTracking()
            .Where(product => ids.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id, cancellationToken);

        return known.ToDictionary(pair => pair.Key, pair => AnswerOf(pair.Value.ProductId is { } id ? products.GetValueOrDefault(id) : null));
    }

    /// <summary>What an item with a product, or with none, is.</summary>
    /// <param name="product">The product of its match.</param>
    internal static ItemAnswer AnswerOf(Product? product) =>
        product is null ? new NotAProduct() : new SortedProduct(product.Id, product.Name);

    private Task<List<UnmatchedItem>> UnmatchedAsync(CancellationToken cancellationToken) =>
    (
        from purchase in context.Purchases.AsNoTracking()
        from item in purchase.Items
        where item.Text != null && !context.ItemMatches.Any(match => match.PurchaseId == item.PurchaseId && match.Position == item.Position)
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

    // Shops and texts are asked for apart, so a text of another shop can come along
    private async Task<Dictionary<SpellingKey, Spelling>> KnownAsync(IEnumerable<SpellingKey> keys, CancellationToken cancellationToken)
    {
        SpellingKey[] asked = [.. keys.Distinct()];
        MerchantKey[] shops = [.. asked.Select(key => key.Shop).Distinct()];
        SpellingText[] texts = [.. asked.Select(key => key.Text).Distinct()];

        return await context.Spellings
            .AsNoTracking()
            .Where(spelling => shops.Contains(spelling.ShopKey) && texts.Contains(spelling.Text))
            .ToDictionaryAsync(spelling => spelling.Key, cancellationToken);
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

    // The product and group that came with an answer and that nothing else uses
    private async Task<IReadOnlyList<object>> AddedWithAsync(Spelling spelling, CancellationToken cancellationToken)
    {
        if (!spelling.AddedProduct || await ProductAsync(spelling.ProductId, cancellationToken) is not { } product)
        {
            return [];
        }

        if (await context.Spellings.AnyAsync(other => other.ProductId == product.Id && other.Id != spelling.Id, cancellationToken)
            || await context.ItemMatches.AnyAsync(match => match.ProductId == product.Id && match.SpellingId != spelling.Id, cancellationToken))
        {
            return [];
        }

        if (!spelling.AddedGroup
            || product.GroupId is not { } groupId
            || await context.Products.AnyAsync(other => other.GroupId == groupId && other.Id != product.Id, cancellationToken)
            || await context.ProductGroups.AsNoTracking().SingleOrDefaultAsync(group => group.Id == groupId, cancellationToken) is not { } group)
        {
            return [product];
        }

        return [product, group];
    }
}

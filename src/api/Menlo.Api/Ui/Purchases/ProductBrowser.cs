using Menlo.Application.Purchases;
using Menlo.Lib.Budget;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Api.Ui.Purchases;

/// <summary>How many items were bought in a month, and how many of them a member sorted.</summary>
public sealed record MonthCount(int Sorted, int Items);

/// <summary>A group with its number of products.</summary>
public sealed record GroupCount(ProductGroupId Id, string Name, int Products);

/// <summary>The groups, by name, and how many products are in none.</summary>
public sealed record GroupCounts(IReadOnlyList<GroupCount> Groups, int WithoutGroup);

/// <summary>A product that was found. The text is the one that a receipt printed, when the name isn't what was found.</summary>
public sealed record FoundProduct(ProductId Id, string Name, string? Group, string? Text = null);

/// <summary>What goes along when a product is joined with another one.</summary>
public sealed record JoinCounts(int Items, int Texts);

/// <summary>An item that is a product, with where it was bought.</summary>
public sealed record BoughtItem(PurchasedItemId Id, DateOnly Date, string? Shop, bool IsRefund, PurchasedItem Item, MatchOrigin Origin);

/// <summary>An item that can be moved. The shop is null when it isn't known.</summary>
public sealed record MovableItem(string? Text, string? Shop, ProductId Product, MatchOrigin Origin);

/// <summary>A text that is a product. The shop is null when it isn't known.</summary>
public sealed record ProductSpelling(SpellingId Id, string Text, string? Shop, int Items);

/// <summary>A product with a page of the items it was bought as, the newest first.</summary>
public sealed record ProductDetails(
    Product Product,
    string? Group,
    int Bought,
    int Returned,
    int Page,
    IReadOnlyList<BoughtItem> Items,
    IReadOnlyList<ProductSpelling> Spellings);

/// <summary>
/// Looks products up: by group, by name, by what a receipt printed, and one with every time it was bought.
/// </summary>
/// <param name="context">Where they are kept.</param>
/// <param name="time">The clock.</param>
public sealed class ProductBrowser(IPurchaseContext context, TimeProvider time)
{
    /// <summary>The most products that a search lists.</summary>
    public const int MostFound = 20;

    /// <summary>How many items a page of a product has.</summary>
    public const int ItemsPerPage = 10;

    /// <summary>Counts this month's items, by the date in South Africa.</summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<MonthCount> MonthAsync(CancellationToken cancellationToken)
    {
        DateOnly month = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        DateOnly next = month.AddMonths(1);
        var items =
            from purchase in context.Purchases.AsNoTracking()
            where purchase.Date >= month && purchase.Date < next
            from item in purchase.Items
            select new { item.PurchaseId, item.Position };

        return new MonthCount(
            await context.ItemMatches.CountAsync(
                match => (match.Origin == MatchOrigin.Answer || match.Origin == MatchOrigin.ByHand)
                         && items.Any(item => item.PurchaseId == match.PurchaseId && item.Position == match.Position),
                cancellationToken),
            await items.CountAsync(cancellationToken));
    }

    /// <summary>Counts the products of every group.</summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<GroupCounts> GroupsAsync(CancellationToken cancellationToken)
    {
        List<GroupCount> groups = await context.ProductGroups
            .AsNoTracking()
            .OrderBy(group => group.Name.ToLower())
            .Select(group => new GroupCount(group.Id, group.Name, context.Products.Count(product => product.GroupId == group.Id)))
            .ToListAsync(cancellationToken);

        return new GroupCounts(groups, await context.Products.CountAsync(product => product.GroupId == null, cancellationToken));
    }

    /// <summary>Lists the products of a group, or those without one, by name.</summary>
    /// <param name="filter">Which ones.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<IReadOnlyList<FoundProduct>> InGroupAsync(GroupFilter filter, CancellationToken cancellationToken)
    {
        ProductGroupId? groupId = filter.Id;

        return await context.Products
            .AsNoTracking()
            .Where(product => product.GroupId == groupId)
            .OrderBy(product => product.Name.ToLower())
            .Select(product => new FoundProduct(product.Id, product.Name, null, null))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Finds products with a text in their name, those that start with it first, and after them those with the text on a
    /// receipt. A size in the text doesn't count for a receipt, as it doesn't for a spelling.
    /// </summary>
    /// <param name="text">The text, in any case.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>At most one product more than are listed.</returns>
    public async Task<IReadOnlyList<FoundProduct>> SearchAsync(string text, CancellationToken cancellationToken)
    {
        string name = text.ToLower();
        List<FoundProduct> named = await context.Products
            .AsNoTracking()
            .Where(product => product.Name.ToLower().Contains(name))
            .OrderByDescending(product => product.Name.ToLower().StartsWith(name))
            .ThenBy(product => product.Name.ToLower())
            .Take(MostFound + 1)
            .LeftJoin(context.ProductGroups, product => product.GroupId, group => group.Id, (product, group) => new FoundProduct(product.Id, product.Name, group!.Name, null))
            .ToListAsync(cancellationToken);
        if (named.Count > MostFound)
        {
            return named;
        }

        string printed = SpellingText.Of(text).Value;
        IQueryable<Spelling> spellings = context.Spellings.Where(spelling => ((string)(object)spelling.Text).Contains(printed));
        var spelled = await context.Products
            .AsNoTracking()
            .Where(product => !product.Name.ToLower().Contains(name) && spellings.Any(spelling => spelling.ProductId == product.Id))
            .OrderBy(product => product.Name.ToLower())
            .Select(product => new
            {
                product.Id,
                product.Name,
                Group = context.ProductGroups.Where(group => group.Id == product.GroupId).Select(group => group.Name).FirstOrDefault(),
                Text = spellings.Where(spelling => spelling.ProductId == product.Id).Min(spelling => (string)(object)spelling.Text)
            })
            .Take(MostFound + 1 - named.Count)
            .ToListAsync(cancellationToken);

        return [.. named, .. spelled.Select(product => new FoundProduct(product.Id, product.Name, product.Group, product.Text))];
    }

    /// <summary>Finds a product, or null when it isn't there.</summary>
    /// <param name="id">The product.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public Task<Product?> FindAsync(ProductId id, CancellationToken cancellationToken) =>
        context.Products.AsNoTracking().SingleOrDefaultAsync(product => product.Id == id, cancellationToken);

    /// <summary>Finds a group, or null when it isn't there.</summary>
    /// <param name="id">The group.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public Task<ProductGroup?> FindAsync(ProductGroupId id, CancellationToken cancellationToken) =>
        context.ProductGroups.AsNoTracking().SingleOrDefaultAsync(group => group.Id == id, cancellationToken);

    /// <summary>Counts the products of a group.</summary>
    /// <param name="id">The group.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public Task<int> CountAsync(ProductGroupId id, CancellationToken cancellationToken) =>
        context.Products.CountAsync(product => product.GroupId == id, cancellationToken);

    /// <summary>Counts what goes along when a product is joined with another one.</summary>
    /// <param name="id">The product.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<JoinCounts> CountAsync(ProductId id, CancellationToken cancellationToken) => new(
        await context.ItemMatches.CountAsync(match => match.ProductId == id, cancellationToken),
        await context.Spellings.CountAsync(spelling => spelling.ProductId == id, cancellationToken));

    /// <summary>Finds a text that is a product, or null when it isn't there or isn't one.</summary>
    /// <param name="id">The spelling.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<(string Text, ProductId Product, int Items)?> SpellingAsync(SpellingId id, CancellationToken cancellationToken)
    {
        Spelling? found = await context.Spellings.AsNoTracking().SingleOrDefaultAsync(spelling => spelling.Id == id, cancellationToken);

        return found?.ProductId is { } product
            ? (found.Text.Value, product, await context.ItemMatches.CountAsync(match => match.SpellingId == id, cancellationToken))
            : null;
    }

    /// <summary>Finds a sorted item and its product, or null when the item isn't a product.</summary>
    /// <param name="id">The item.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<MovableItem?> ItemAsync(PurchasedItemId id, CancellationToken cancellationToken)
    {
        var found = await (
            from purchase in context.Purchases.AsNoTracking()
            where purchase.Id == id.PurchaseId
            from item in purchase.Items
            where item.Position == id.Position
            join match in context.ItemMatches on new { item.PurchaseId, item.Position } equals new { match.PurchaseId, match.Position }
            select new { item.Text, purchase.Shop, match.ProductId, match.Origin }).SingleOrDefaultAsync(cancellationToken);

        return found?.ProductId is { } product ? new MovableItem(found.Text, found.Shop, product, found.Origin) : null;
    }

    /// <summary>Reads a product with a page of its items, or null when it isn't there.</summary>
    /// <param name="id">The product.</param>
    /// <param name="page">The page, from 1. After the last one is the last one.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<ProductDetails?> DetailsAsync(ProductId id, int page, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } product)
        {
            return null;
        }

        var items =
            from match in context.ItemMatches.AsNoTracking()
            where match.ProductId == id
            join purchase in context.Purchases.IgnoreAutoIncludes() on match.PurchaseId equals purchase.Id
            from item in purchase.Items
            where item.Position == match.Position
            select new { Purchase = purchase, Item = item, match.Origin };
        int returned = await items.CountAsync(item => item.Purchase.IsRefund, cancellationToken);
        int all = await items.CountAsync(cancellationToken);
        int shown = Math.Clamp(page, 1, Math.Max(1, (all + ItemsPerPage - 1) / ItemsPerPage));
        var listed = await items
            .OrderByDescending(item => item.Purchase.Date)
            .ThenByDescending(item => item.Purchase.AuditInfo.CreatedAt)
            .ThenBy(item => item.Purchase.Id)
            .ThenBy(item => item.Item.Position)
            .Skip((shown - 1) * ItemsPerPage)
            .Take(ItemsPerPage)
            .Select(item => new { item.Purchase.Date, item.Purchase.Shop, item.Purchase.IsRefund, item.Item, item.Origin })
            .ToListAsync(cancellationToken);

        return new ProductDetails(
            product,
            product.GroupId is { } group ? (await FindAsync(group, cancellationToken))?.Name : null,
            all - returned,
            returned,
            shown,
            [.. listed.Select(item => new BoughtItem(new PurchasedItemId(item.Item.PurchaseId, item.Item.Position), item.Date, item.Shop, item.IsRefund, item.Item, item.Origin))],
            await SpellingsAsync(id, cancellationToken));
    }

    private async Task<IReadOnlyList<ProductSpelling>> SpellingsAsync(ProductId id, CancellationToken cancellationToken)
    {
        var spellings = await context.Spellings
            .AsNoTracking()
            .Where(spelling => spelling.ProductId == id)
            .Select(spelling => new { spelling.Id, spelling.Text, spelling.ShopKey, Items = context.ItemMatches.Count(match => match.SpellingId == spelling.Id) })
            .ToListAsync(cancellationToken);
        MerchantKey?[] keys = [.. spellings.Select(spelling => spelling.ShopKey).Distinct()];

        // A spelling knows only the shop's key, and the purchases have its name as it was printed
        Dictionary<MerchantKey, string?> shops = await context.Purchases
            .AsNoTracking()
            .Where(purchase => purchase.ShopKey != null && keys.Contains(purchase.ShopKey))
            .GroupBy(purchase => purchase.ShopKey!)
            .Select(purchases => new { purchases.Key, Shop = purchases.Max(purchase => purchase.Shop) })
            .ToDictionaryAsync(shop => shop.Key, shop => shop.Shop, cancellationToken);

        return
        [
            .. spellings
                .Select(spelling => new ProductSpelling(
                    spelling.Id,
                    spelling.Text.Value,
                    shops.GetValueOrDefault(spelling.ShopKey) ?? (spelling.ShopKey.Value.Length == 0 ? null : spelling.ShopKey.Value),
                    spelling.Items))
                .OrderBy(spelling => spelling.Text, StringComparer.Ordinal)
                .ThenBy(spelling => spelling.Shop, StringComparer.OrdinalIgnoreCase)
        ];
    }
}

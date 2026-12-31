using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using System.Globalization;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The addresses that correct products, texts, items and groups. A GET of one answers its form, and a POST saves it.
/// </summary>
public static class ProductUrls
{
    /// <summary>The start of every product's address.</summary>
    public const string Products = $"{PurchasesQuery.Path}/products";

    /// <summary>The page with the groups.</summary>
    public const string Groups = $"{PurchasesQuery.Path}/groups";

    /// <summary>The name of a product.</summary>
    public static string Name(ProductId id) => $"{Products}/{id}/name";

    /// <summary>The group of a product.</summary>
    public static string Group(ProductId id) => $"{Products}/{id}/group";

    /// <summary>Joining a product with another one.</summary>
    public static string Join(ProductId id) => $"{Products}/{id}/join";

    /// <summary>Joining a product with a product that is chosen already.</summary>
    public static string Join(ProductId id, ProductId other) => $"{Join(id)}?{PurchasesEndpoints.ProductField}={other}";

    /// <summary>Moving a text to another product.</summary>
    public static string Move(SpellingId id) => $"{PurchasesQuery.Path}/spellings/{id}/move";

    /// <summary>Moving one item to another product.</summary>
    public static string Move(PurchasedItemId id) => $"{PurchasesQuery.Path}/items/{id}/move";

    /// <summary>The name of a group.</summary>
    public static string Name(ProductGroupId id) => $"{Groups}/{id}/name";

    /// <summary>Joining a group with another one.</summary>
    public static string Join(ProductGroupId id) => $"{Groups}/{id}/join";

    /// <summary>Joining a group with a group that is chosen already.</summary>
    public static string Join(ProductGroupId id, ProductGroupId other) => $"{Join(id)}?{NewProductFormModel.GroupField}={other}";

    /// <summary>The products that can be chosen in place of one.</summary>
    public static string Others(ProductId id) => $"{PurchasesQuery.SearchPath}?{PurchasesEndpoints.ExceptKey}={id}";
}

/// <summary>
/// The state in the address of a product's page.
/// </summary>
/// <param name="Id">The product.</param>
/// <param name="Page">The page of its items, from 1.</param>
/// <param name="View">The path in Menlo that Back goes to, or <see langword="null"/> for the Purchases page.</param>
public sealed record ProductQuery(ProductId Id, int Page = 1, string? View = null)
{
    private const string PageKey = "page";

    /// <summary>Reads the address of a product.</summary>
    public static ProductQuery From(ProductId id, HttpRequest request) => From(id, key => request.Query[key]);

    /// <summary>The product page a request was sent from, or <see langword="null"/> when it was another page.</summary>
    public static ProductQuery? Current(HttpRequest request)
    {
        if (!Uri.TryCreate(request.Headers["HX-Current-URL"], UriKind.Absolute, out Uri? page)
            || !page.AbsolutePath.StartsWith($"{ProductUrls.Products}/", StringComparison.Ordinal)
            || !Guid.TryParse(page.AbsolutePath.AsSpan(ProductUrls.Products.Length + 1), out Guid id))
        {
            return null;
        }

        Dictionary<string, StringValues> values = QueryHelpers.ParseQuery(page.Query);

        return From(new ProductId(id), key => values.GetValueOrDefault(key));
    }

    /// <summary>The page's address.</summary>
    public string Url()
    {
        QueryBuilder query = [];
        if (Page > 1)
        {
            query.Add(PageKey, Page.ToString(CultureInfo.InvariantCulture));
        }

        if (View is { } view)
        {
            query.Add(PurchasesUrls.ViewKey, view);
        }

        return $"{ProductUrls.Products}/{Id}{query}";
    }

    private static ProductQuery From(ProductId id, Func<string, StringValues> value) => new(
        id,
        int.TryParse(value(PageKey), NumberStyles.None, CultureInfo.InvariantCulture, out int page) && page > 0 ? page : 1,
        PurchasesUrls.PathIn(value(PurchasesUrls.ViewKey).ToString()));
}

/// <summary>
/// A product: its name and group, every time it was bought, and the texts that receipts print for it.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="Group">Its group, or that it has none.</param>
/// <param name="Bought">How often it was bought.</param>
/// <param name="Items">A page of the items, the newest first.</param>
/// <param name="Shown">Which items those are, such as "11 to 20 of 47", or <see langword="null"/> when they are all.</param>
/// <param name="NewerUrl">The page before this one, or <see langword="null"/>.</param>
/// <param name="OlderUrl">The page after this one, or <see langword="null"/>.</param>
/// <param name="Spellings">The texts.</param>
/// <param name="SpellingsTitle">How many texts there are.</param>
/// <param name="BackUrl">Where Back goes to.</param>
/// <param name="Edit">Where it can be corrected, or <see langword="null"/> when the member may not.</param>
public sealed record ProductPageModel(
    string Name,
    string Group,
    string Bought,
    IReadOnlyList<BoughtRow> Items,
    string? Shown,
    string? NewerUrl,
    string? OlderUrl,
    IReadOnlyList<SpellingRow> Spellings,
    string SpellingsTitle,
    string BackUrl,
    ProductEditUrls? Edit)
{
    /// <summary>The id of the region's element.</summary>
    public const string RegionId = "product";

    /// <summary>The selector of the region.</summary>
    public const string Selector = $"#{RegionId}";

    /// <summary>Whether the title over the items takes focus, because the control that had it is gone.</summary>
    public bool FocusItems { get; init; }

    /// <summary>What the browser's tab is called after the name changed, or <see langword="null"/> to leave it.</summary>
    public string? TabTitle { get; init; }

    /// <summary>The page of a product.</summary>
    /// <param name="product">The product.</param>
    /// <param name="query">The state of the page.</param>
    /// <param name="canEdit">Whether the member may correct it.</param>
    public static ProductPageModel Of(ProductDetails product, ProductQuery query, bool canEdit)
    {
        ProductQuery here = query with { Page = product.Page };
        int all = product.Bought + product.Returned;
        int before = (product.Page - 1) * ProductBrowser.ItemsPerPage;
        int last = before + product.Items.Count;

        return new ProductPageModel(
            product.Product.Name,
            product.Group ?? PurchasesPresentation.NoGroup,
            PurchasesPresentation.Bought(product.Bought, product.Returned),
            [.. product.Items.Select(item => BoughtRow.Of(item, here.Url(), canEdit))],
            product.Items.Count == all ? null : string.Create(CultureInfo.InvariantCulture, $"{before + 1} to {last} of {all}"),
            before > 0 ? (here with { Page = product.Page - 1 }).Url() : null,
            last < all ? (here with { Page = product.Page + 1 }).Url() : null,
            [
                .. product.Spellings.Select(spelling => new SpellingRow(
                    spelling.Text,
                    $"{spelling.Shop ?? PurchasesPresentation.NoShop} · {PurchasesPresentation.Items(spelling.Items)}",
                    canEdit ? ProductUrls.Move(spelling.Id) : null,
                    $"move-text-{spelling.Id}"))
            ],
            $"Spellings, {PurchasesPresentation.Texts(product.Spellings.Count)}",
            query.View ?? PurchasesQuery.Path,
            canEdit ? new ProductEditUrls(ProductUrls.Name(query.Id), ProductUrls.Group(query.Id), ProductUrls.Join(query.Id)) : null);
    }

    /// <summary>The attributes of a link to another page of the items.</summary>
    /// <param name="url">The link's address.</param>
    public static IReadOnlyDictionary<string, object> GoTo(string url) => new Dictionary<string, object>
    {
        ["hx-get"] = url,
        ["hx-target"] = Selector,
        ["hx-select"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-replace-url"] = "true",
        ["hx-sync"] = $"{Selector}:replace"
    };
}

/// <summary>Where a product can be corrected.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Group">Its group.</param>
/// <param name="Join">Joining it with another one.</param>
public sealed record ProductEditUrls(string Name, string Group, string Join);

/// <summary>
/// One time a product was bought.
/// </summary>
/// <param name="Date">The date.</param>
/// <param name="Shop">The shop, or that it isn't known.</param>
/// <param name="Text">What the receipt says.</param>
/// <param name="Size">The size, or <see langword="null"/>.</param>
/// <param name="Price">What was paid for it, or "Price not read".</param>
/// <param name="FullPrice">The price before a discount, or <see langword="null"/> without one.</param>
/// <param name="IsReturned">Whether it was returned.</param>
/// <param name="ReceiptUrl">Its receipt, with the item marked.</param>
/// <param name="MoveUrl">Where it can be moved, or <see langword="null"/> when the member may not.</param>
/// <param name="Label">What tells it from the other ones, for a screen reader.</param>
/// <param name="MoveId">The id of the button that moves it.</param>
/// <param name="IsByMenlo">Whether Menlo matched it with its searches.</param>
public sealed record BoughtRow(
    string Date,
    string Shop,
    string Text,
    string? Size,
    string Price,
    string? FullPrice,
    bool IsReturned,
    string ReceiptUrl,
    string? MoveUrl,
    string Label,
    string MoveId,
    bool IsByMenlo)
{
    /// <summary>The row of an item.</summary>
    /// <param name="bought">The item.</param>
    /// <param name="view">The page that the receipt closes back to.</param>
    /// <param name="canEdit">Whether the member may move it.</param>
    public static BoughtRow Of(BoughtItem bought, string view, bool canEdit)
    {
        string date = bought.Date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        string text = bought.Item.Text ?? "Text not read";

        return new BoughtRow(
            date,
            bought.Shop ?? PurchasesPresentation.NoShop,
            text,
            bought.Item.Size,
            bought.Item.Paid is { } paid ? MoneyFormat.Rand(paid.Amount) : "Price not read",
            bought.Item is { Price: { } price, Discount: not null } ? $"Full price {MoneyFormat.Rand(price.Amount)}" : null,
            bought.IsRefund,
            PurchasesUrls.MarkedReceipt(bought.Id, view),
            canEdit ? ProductUrls.Move(bought.Id) : null,
            $"{text}, {date}",
            $"move-item-{bought.Id}",
            PurchasesPresentation.IsByMenlo(bought.Origin));
    }
}

/// <summary>A text that receipts print for a product.</summary>
/// <param name="Text">The text.</param>
/// <param name="Where">The shop, and how many items follow it.</param>
/// <param name="MoveUrl">Where it can be moved, or <see langword="null"/> when the member may not.</param>
/// <param name="MoveId">The id of the button that moves it.</param>
public sealed record SpellingRow(string Text, string Where, string? MoveUrl, string MoveId);

/// <summary>
/// The page where groups are managed.
/// </summary>
/// <param name="Groups">The groups, by name.</param>
/// <param name="CanEdit">Whether the member may change them.</param>
public sealed record ProductGroupsModel(IReadOnlyList<ProductGroupRow> Groups, bool CanEdit)
{
    /// <summary>The id of the region's element.</summary>
    public const string RegionId = "product-groups";

    /// <summary>The selector of the region.</summary>
    public const string Selector = $"#{RegionId}";

    /// <summary>Whether the title of the list takes focus, because the control that had it is gone.</summary>
    public bool FocusTitle { get; init; }

    /// <summary>The page.</summary>
    /// <param name="counts">The groups.</param>
    /// <param name="canEdit">Whether the member may change them.</param>
    public static ProductGroupsModel Of(GroupCounts counts, bool canEdit) => new(
        [
            .. counts.Groups.Select(group => new ProductGroupRow(
                group.Name,
                PurchasesPresentation.ProductsIn(group.Products),
                new PurchasesQuery(Group: new GroupFilter(group.Id)).Url(),
                ProductUrls.Name(group.Id),
                counts.Groups.Count > 1 ? ProductUrls.Join(group.Id) : null,
                group.Id.ToString()))
        ],
        canEdit);
}

/// <summary>A group that can be changed.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Products">Its number of products.</param>
/// <param name="Url">Its products.</param>
/// <param name="NameUrl">Where it is renamed.</param>
/// <param name="JoinUrl">Where it is joined with another one, or <see langword="null"/> when there is no other.</param>
/// <param name="Id">What tells its buttons from those of the others.</param>
public sealed record ProductGroupRow(string Name, string Products, string Url, string NameUrl, string? JoinUrl, string Id);

/// <summary>The form that adds a group.</summary>
/// <param name="Name">What was typed.</param>
/// <param name="Error">Why it is refused, or <see langword="null"/>.</param>
public sealed record AddGroupModel(string Name = "", string? Error = null);

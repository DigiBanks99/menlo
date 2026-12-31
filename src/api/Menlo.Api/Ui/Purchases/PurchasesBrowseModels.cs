using System.Globalization;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The Purchases page: the items to sort, and the products under them.
/// </summary>
/// <param name="Sorting">The items to sort.</param>
/// <param name="Browse">The products.</param>
public sealed record PurchasesScreenModel(PurchasesPageModel Sorting, PurchasesBrowseModel Browse);

/// <summary>
/// What is under the items to sort, and the line under the page's title.
/// </summary>
/// <param name="Month">How many of this month's items a member sorted, or <see langword="null"/> without items.</param>
/// <param name="Search">What is searched for.</param>
/// <param name="Found">What is listed.</param>
public sealed record PurchasesBrowseModel(string? Month, string Search, PurchasesFoundModel Found);

/// <summary>
/// The groups, or the products of one of them or of a search.
/// </summary>
/// <param name="Title">What is listed.</param>
/// <param name="Message">How many there are.</param>
/// <param name="Groups">The groups, or empty when products are listed.</param>
/// <param name="Products">The products, or empty when groups are listed.</param>
/// <param name="GroupsUrl">The way back to the groups, or <see langword="null"/> when they are listed.</param>
/// <param name="ManageUrl">Where groups are managed, or <see langword="null"/> when the member may not, or products are listed.</param>
/// <param name="FocusTitle">Whether the title takes focus, because the link that was used is gone.</param>
public sealed record PurchasesFoundModel(
    string Title,
    string? Message,
    IReadOnlyList<GroupTile> Groups,
    IReadOnlyList<ProductRow> Products,
    string? GroupsUrl = null,
    string? ManageUrl = null,
    bool FocusTitle = false)
{
    /// <summary>The attributes that load this again after an item was sorted, with the line under the page's title.</summary>
    public static IReadOnlyDictionary<string, object> Reload { get; } = new Dictionary<string, object>
    {
        ["hx-get"] = string.Empty,
        ["hx-trigger"] = $"{Shared.UiEvents.PurchasesChanged} from:body",
        ["hx-target"] = "this",
        ["hx-select"] = $"#{PurchasesRegion.FoundId}",
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = "this:replace"
    };

    /// <summary>
    /// A tile for each group. Those with products come first, then the products without a group, then the empty groups.
    /// </summary>
    /// <param name="counts">The groups, by name.</param>
    /// <param name="canEdit">Whether the member may manage them.</param>
    public static PurchasesFoundModel OfGroups(GroupCounts counts, bool canEdit) => new(
        "Browse by group",
        null,
        [
            .. counts.Groups.Where(group => group.Products > 0).Select(TileOf),
            .. counts.WithoutGroup > 0 ? new[] { new GroupTile(PurchasesPresentation.NoGroup, PurchasesPresentation.Products(counts.WithoutGroup), UrlOf(GroupFilter.NoGroup)) } : [],
            .. counts.Groups.Where(group => group.Products == 0).Select(TileOf)
        ],
        [],
        ManageUrl: canEdit ? ProductUrls.Groups : null);

    /// <summary>The products of a group.</summary>
    /// <param name="name">The group's name.</param>
    /// <param name="filter">The group.</param>
    /// <param name="products">Its products.</param>
    public static PurchasesFoundModel OfGroup(string name, GroupFilter filter, IReadOnlyList<FoundProduct> products) => new(
        name,
        PurchasesPresentation.ProductsIn(products.Count),
        [],
        RowsOf(products, new PurchasesQuery(Group: filter)),
        PurchasesQuery.Path);

    /// <summary>What a search found.</summary>
    /// <param name="search">What was typed.</param>
    /// <param name="products">The products, at most one more than are listed.</param>
    public static PurchasesFoundModel OfSearch(string search, IReadOnlyList<FoundProduct> products) => new(
        $"Search for \u201c{search}\u201d",
        products.Count switch
        {
            0 => "No product has this in its name or on a receipt.",
            > ProductBrowser.MostFound => string.Create(CultureInfo.InvariantCulture, $"The first {ProductBrowser.MostFound} products. Type more to find another."),
            int count => PurchasesPresentation.Products(count)
        },
        [],
        RowsOf(products.Take(ProductBrowser.MostFound), new PurchasesQuery(Search: search)));

    private static GroupTile TileOf(GroupCount group) =>
        new(group.Name, PurchasesPresentation.ProductsIn(group.Products), UrlOf(new GroupFilter(group.Id)));

    private static string UrlOf(GroupFilter filter) => new PurchasesQuery(Group: filter).Url();

    private static ProductRow[] RowsOf(IEnumerable<FoundProduct> products, PurchasesQuery from) =>
        [.. products.Select(product => new ProductRow(product.Name, product.Group, product.Text, new ProductQuery(product.Id, View: from.Url()).Url()))];
}

/// <summary>A group to open.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Products">Its number of products.</param>
/// <param name="Url">Its products.</param>
public sealed record GroupTile(string Name, string Products, string Url);

/// <summary>A product to open.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Group">Its group, or <see langword="null"/> when it has none or all of the list is in one.</param>
/// <param name="Text">The text of a receipt that was found, or <see langword="null"/> when its name was.</param>
/// <param name="Url">Its page.</param>
public sealed record ProductRow(string Name, string? Group, string? Text, string Url);

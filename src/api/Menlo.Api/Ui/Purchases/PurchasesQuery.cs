using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// What is open under "What is it?".
/// </summary>
public enum SortingStep
{
    /// <summary>The choices.</summary>
    Choose,

    /// <summary>The search for a product.</summary>
    Search,

    /// <summary>The name and group of a new product.</summary>
    New
}

/// <summary>
/// The state in the address of the Purchases page.
/// </summary>
/// <param name="Item">The item that is open, or <see langword="null"/> for the first one.</param>
/// <param name="Step">What is open under "What is it?".</param>
public sealed record PurchasesQuery(PurchasedItemId? Item = null, SortingStep Step = SortingStep.Choose)
{
    /// <summary>The page's path.</summary>
    public const string Path = "/purchases";

    /// <summary>Where products are searched.</summary>
    public const string SearchPath = $"{Path}/products/search";

    /// <summary>Reads the address. Anything it doesn't know is no choice.</summary>
    public static PurchasesQuery From(HttpRequest request) => new(
        PurchasedItemId.TryParse(request.Query["item"], null, out PurchasedItemId item) ? item : null,
        request.Query["as"].ToString() switch
        {
            "search" => SortingStep.Search,
            "new" => SortingStep.New,
            _ => SortingStep.Choose
        });

    /// <summary>The page's address.</summary>
    public string Url() => (Item, Step) switch
    {
        (null, _) => Path,
        ({ } item, SortingStep.Search) => $"{Path}?item={item}&as=search",
        ({ } item, SortingStep.New) => $"{Path}?item={item}&as=new",
        ({ } item, _) => $"{Path}?item={item}"
    };

    /// <summary>The address that saves what an item is.</summary>
    public static string AnswerUrl(PurchasedItemId item) => $"{Path}/items/{item}/answer";

    /// <summary>The address that takes the answer for an item back.</summary>
    public static string UndoUrl(PurchasedItemId item) => $"{AnswerUrl(item)}/undo";

    /// <summary>The address that puts an item behind the others.</summary>
    public static string NotNowUrl(PurchasedItemId item) => $"{Path}/items/{item}/not-now";
}

/// <summary>
/// The region of the Purchases page, and how what is in it swaps it.
/// </summary>
internal static class PurchasesRegion
{
    /// <summary>The id of the region's element.</summary>
    public const string Id = "purchases-region";

    /// <summary>The id of the element with the products that were found.</summary>
    public const string ProductsId = "purchases-products";

    /// <summary>The id of the link back to the choices.</summary>
    public const string BackId = "purchases-back";

    private const string Selector = $"#{Id}";

    /// <summary>Whether a request comes from the link back, which is gone after the swap, so the title takes focus.</summary>
    public static bool IsBack(HttpRequest request) => request.Headers["HX-Trigger"] == BackId;

    /// <summary>The attributes of a link within the page.</summary>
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

    /// <summary>
    /// The attributes of a form or button that changes something. The answer is the region alone. A second press while
    /// the first is on its way is dropped, so it can't answer the next item.
    /// </summary>
    /// <param name="action">The address.</param>
    public static IReadOnlyDictionary<string, object> Send(string action) => new Dictionary<string, object>
    {
        ["hx-post"] = action,
        ["hx-target"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = $"{Selector}:drop"
    };
}

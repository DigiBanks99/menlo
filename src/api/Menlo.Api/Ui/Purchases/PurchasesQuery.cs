using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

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
/// The products that are listed: those of one group, or those that have none.
/// </summary>
/// <param name="Id">The group, or <see langword="null"/> for the products without one.</param>
public sealed record GroupFilter(ProductGroupId? Id)
{
    private const string None = "none";

    /// <summary>The products without a group.</summary>
    public static GroupFilter NoGroup { get; } = new(default(ProductGroupId?));

    /// <summary>Reads it from an address, or <see langword="null"/> when it isn't one.</summary>
    public static GroupFilter? From(string? value) =>
        value == None ? NoGroup
        : Guid.TryParse(value, out Guid id) ? new GroupFilter(new ProductGroupId(id))
        : null;

    /// <summary>How it is in an address.</summary>
    public override string ToString() => Id?.ToString() ?? None;
}

/// <summary>
/// The state in the address of the Purchases page. It has two parts that don't know about each other: the item that is being
/// sorted, and what is listed under it.
/// </summary>
/// <param name="Item">The item that is open, or <see langword="null"/> for the first one.</param>
/// <param name="Step">What is open under "What is it?".</param>
/// <param name="Search">What is searched for, or <see langword="null"/>. It counts before a group.</param>
/// <param name="Group">The products that are listed, or <see langword="null"/> for the groups.</param>
public sealed record PurchasesQuery(PurchasedItemId? Item = null, SortingStep Step = SortingStep.Choose, string? Search = null, GroupFilter? Group = null)
{
    /// <summary>The page's path.</summary>
    public const string Path = "/purchases";

    /// <summary>Where products are searched.</summary>
    public const string SearchPath = $"{Path}/products/search";

    /// <summary>The query-string value with what is searched for.</summary>
    public const string SearchKey = "q";

    private const string ItemKey = "item";
    private const string StepKey = "as";
    private const string GroupKey = "group";

    /// <summary>
    /// Reads the address. Anything it doesn't know is no choice. A part of the page that is asked for on its own keeps the
    /// other part as the browser has it.
    /// </summary>
    public static PurchasesQuery From(HttpRequest request)
    {
        PurchasesQuery asked = From(key => request.Query[key]);

        return request.Headers["HX-Target"].ToString() switch
        {
            PurchasesRegion.Id => Current(request) with { Item = asked.Item, Step = asked.Step },
            PurchasesRegion.FoundId => Current(request) with { Search = asked.Search, Group = asked.Group },
            _ => asked
        };
    }

    /// <summary>The state of the page that a request was sent from. It is empty when that is another page.</summary>
    public static PurchasesQuery Current(HttpRequest request)
    {
        if (!Uri.TryCreate(request.Headers["HX-Current-URL"], UriKind.Absolute, out Uri? page) || page.AbsolutePath != Path)
        {
            return new PurchasesQuery();
        }

        Dictionary<string, StringValues> values = QueryHelpers.ParseQuery(page.Query);

        return From(key => values.GetValueOrDefault(key));
    }

    /// <summary>The page's address.</summary>
    public string Url()
    {
        QueryBuilder query = [];
        if (Item is { } item)
        {
            query.Add(ItemKey, item.ToString());
            if (StepValue is { } step)
            {
                query.Add(StepKey, step);
            }
        }

        if (Search is { } search)
        {
            query.Add(SearchKey, search);
        }
        else if (Group is { } group)
        {
            query.Add(GroupKey, group.ToString());
        }

        return $"{Path}{query}";
    }

    private string? StepValue => Step switch
    {
        SortingStep.Search => "search",
        SortingStep.New => "new",
        _ => null
    };

    private static PurchasesQuery From(Func<string, StringValues> value)
    {
        string search = value(SearchKey).ToString().Trim();

        return new PurchasesQuery(
            PurchasedItemId.TryParse(value(ItemKey), null, out PurchasedItemId item) ? item : null,
            value(StepKey).ToString() switch
            {
                "search" => SortingStep.Search,
                "new" => SortingStep.New,
                _ => SortingStep.Choose
            },
            search.Length == 0 ? null : search,
            GroupFilter.From(value(GroupKey)));
    }

    /// <summary>The address that saves what an item is.</summary>
    public static string AnswerUrl(PurchasedItemId item) => $"{Path}/items/{item}/answer";

    /// <summary>The address that takes the answer for an item back.</summary>
    public static string UndoUrl(PurchasedItemId item) => $"{AnswerUrl(item)}/undo";

    /// <summary>The address that puts an item behind the others.</summary>
    public static string NotNowUrl(PurchasedItemId item) => $"{Path}/items/{item}/not-now";
}

/// <summary>
/// The regions of the Purchases page, the items to sort and what is listed under them, and how what is in them swaps them.
/// </summary>
internal static class PurchasesRegion
{
    /// <summary>The id of the element with the items to sort.</summary>
    public const string Id = "purchases-region";

    /// <summary>The id of the element with the groups, or with the products of one of them or of a search.</summary>
    public const string FoundId = "purchases-found";

    /// <summary>The id of the element that says how many items were sorted this month.</summary>
    public const string MonthId = "purchases-month";

    /// <summary>The id of the field to search in.</summary>
    public const string SearchId = "purchases-q";

    /// <summary>The id of the element with the products that were found.</summary>
    public const string ProductsId = "purchases-products";

    /// <summary>The id of the link back to the choices.</summary>
    public const string BackId = "purchases-back";

    private const string Selector = $"#{Id}";

    /// <summary>Whether a request comes from the link back, which is gone after the swap, so the title takes focus.</summary>
    public static bool IsBack(HttpRequest request) => request.Headers["HX-Trigger"] == BackId;

    /// <summary>
    /// Whether a request comes from a link to other products or to the groups, which is gone after the swap, so the title
    /// takes focus. Someone who is typing keeps it.
    /// </summary>
    public static bool IsBrowsing(HttpRequest request) => IsFound(request) && !request.Headers.ContainsKey("HX-Trigger");

    /// <summary>Whether what is listed loads itself again, after an item was sorted.</summary>
    public static bool IsReload(HttpRequest request) => request.Headers["HX-Trigger"] == FoundId;

    /// <summary>Whether a request asks only for what is listed.</summary>
    public static bool IsFound(HttpRequest request) => request.Headers["HX-Target"] == FoundId;

    /// <summary>The attributes of a link to another item, or to another step of one.</summary>
    /// <param name="url">The link's address.</param>
    public static IReadOnlyDictionary<string, object> GoTo(string url) => GoTo(url, Selector);

    /// <summary>The attributes of a link to the products of a group, or to the groups.</summary>
    /// <param name="url">The link's address.</param>
    public static IReadOnlyDictionary<string, object> Browse(string url) => GoTo(url, $"#{FoundId}");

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

    private static Dictionary<string, object> GoTo(string url, string selector) => new()
    {
        ["hx-get"] = url,
        ["hx-target"] = selector,
        ["hx-select"] = selector,
        ["hx-swap"] = "outerHTML",
        ["hx-replace-url"] = "true",
        ["hx-sync"] = $"{selector}:replace"
    };
}

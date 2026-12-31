using Menlo.Api.Ui.Shared;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The Purchases page: what there is to sort, with one item open.
/// </summary>
/// <param name="Title">"8 items to sort", or "Everything is sorted".</param>
/// <param name="Open">The open item, or <see langword="null"/> when everything is sorted.</param>
/// <param name="CanEdit">Whether the member may answer.</param>
/// <param name="FocusTitle">Whether the title takes focus, because the control that had it is gone.</param>
/// <param name="Undo">The answer that can be taken back, or <see langword="null"/>.</param>
public sealed record PurchasesPageModel(string Title, OpenItemModel? Open, bool CanEdit, bool FocusTitle = false, UndoAnswerModel? Undo = null)
{
    /// <summary>The page in a state.</summary>
    /// <param name="items">What there is to sort, in order.</param>
    /// <param name="query">The state. An item that isn't there opens the first one.</param>
    /// <param name="canEdit">Whether the member may answer.</param>
    /// <param name="step">What is under "What is it?".</param>
    public static PurchasesPageModel Of(IReadOnlyList<UnsortedItem> items, PurchasesQuery query, bool canEdit, StepModel step)
    {
        return new PurchasesPageModel(
            PurchasesPresentation.ToSort(items.Count),
            items.Count == 0 ? null : OpenItemModel.Of(items, OpenIndex(items, query), step),
            canEdit);
    }

    /// <summary>The item that is open in a state, or <see langword="null"/> when there is nothing to sort.</summary>
    /// <param name="items">What there is to sort, in order.</param>
    /// <param name="query">The state. An item that isn't there opens the first one.</param>
    public static UnsortedItem? OpenIn(IReadOnlyList<UnsortedItem> items, PurchasesQuery query) =>
        items.Count == 0 ? null : items[OpenIndex(items, query)];

    /// <summary>
    /// The item to open after one was answered or put off: the one that took its place, or the first after the last.
    /// </summary>
    /// <param name="before">What there was to sort.</param>
    /// <param name="after">What there is now.</param>
    /// <param name="done">The item.</param>
    public static PurchasedItemId? Next(IReadOnlyList<UnsortedItem> before, IReadOnlyList<UnsortedItem> after, PurchasedItemId done)
    {
        int place = IndexOf(before, done);
        UnsortedItem? next = place >= 0 && place < after.Count && !after[place].Items.Contains(done) ? after[place] : after.FirstOrDefault();

        return next?.Newest.Id;
    }

    private static int OpenIndex(IReadOnlyList<UnsortedItem> items, PurchasesQuery query) =>
        query.Item is { } id ? Math.Max(0, IndexOf(items, id)) : 0;

    private static int IndexOf(IReadOnlyList<UnsortedItem> items, PurchasedItemId id) =>
        items.Index().Where(entry => entry.Item.Items.Contains(id)).Select(entry => entry.Index).FirstOrDefault(-1);
}

/// <summary>
/// The item that is open.
/// </summary>
/// <param name="Id">The item.</param>
/// <param name="Text">What the receipt says.</param>
/// <param name="Shop">The shop, or that it isn't known.</param>
/// <param name="Bought">The date, and the size when there is one, such as "30 Dec 2026 · 450G".</param>
/// <param name="Price">The price, or "Price not read".</param>
/// <param name="ReceiptUrl">Its receipt, with the item marked.</param>
/// <param name="Position">Its position among the items to sort, from 1.</param>
/// <param name="Count">"12 of 150".</param>
/// <param name="NextUrl">The next item, or <see langword="null"/> when there is no other.</param>
/// <param name="Nearby">The items to go to directly: the ten this one is among.</param>
/// <param name="NearbyPosition">Its position among those, from 1.</param>
/// <param name="ShowMarks">Whether <paramref name="Nearby"/> is all there is, so a mark for each fits.</param>
/// <param name="Step">What is under "What is it?".</param>
public sealed record OpenItemModel(
    PurchasedItemId Id,
    string Text,
    string Shop,
    string Bought,
    string Price,
    string ReceiptUrl,
    int Position,
    string Count,
    string? NextUrl,
    IReadOnlyList<MnlStep> Nearby,
    int NearbyPosition,
    bool ShowMarks,
    StepModel Step)
{
    /// <summary>How many items the list beside the open one has.</summary>
    public const int NearbyItems = 10;

    /// <summary>Whether there are other items to go to.</summary>
    public bool HasOthers => NextUrl is not null;

    /// <summary>The address of this item with a step open.</summary>
    public string Url(SortingStep step) => new PurchasesQuery(Id, step).Url();

    /// <summary>The model of the item at an index.</summary>
    public static OpenItemModel Of(IReadOnlyList<UnsortedItem> items, int index, StepModel step)
    {
        UnmatchedItem item = items[index].Newest;
        int first = index / NearbyItems * NearbyItems;
        string date = item.Date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

        return new OpenItemModel(
            item.Id,
            item.Text,
            item.Shop ?? PurchasesPresentation.NoShop,
            item.Size is null ? date : $"{date} · {item.Size}",
            item.Price is { } price ? MoneyFormat.Rand(price.Amount) : "Price not read",
            PurchasesUrls.MarkedReceipt(item.Id),
            index + 1,
            string.Create(CultureInfo.InvariantCulture, $"{index + 1} of {items.Count}"),
            items.Count > 1 ? UrlOf(items[(index + 1) % items.Count]) : null,
            [
                .. items.Skip(first).Take(NearbyItems).Select(near => new MnlStep(
                    $"{near.Newest.Text}, {near.Newest.Shop ?? PurchasesPresentation.NoShop}",
                    MnlTone.Neutral,
                    MnlIconName.ShoppingBasket,
                    UrlOf(near)))
            ],
            index - first + 1,
            items.Count is > 1 and <= NearbyItems,
            step);

        static string UrlOf(UnsortedItem item) => new PurchasesQuery(item.Newest.Id).Url();
    }
}

/// <summary>
/// What is under "What is it?".
/// </summary>
public abstract record StepModel
{
    private StepModel()
    {
    }

    /// <summary>The choices, with the likely products first.</summary>
    /// <param name="Likely">The products that show at once.</param>
    /// <param name="More">The likely products after those.</param>
    public sealed record Choices(IReadOnlyList<ProductResult> Likely, IReadOnlyList<ProductResult> More) : StepModel
    {
        /// <summary>How many likely products show at once.</summary>
        public const int AtOnce = 3;

        /// <summary>The choices without a likely product.</summary>
        public static Choices WithoutProducts { get; } = new([], []);

        /// <summary>The choices with what a search found.</summary>
        /// <param name="found">The likely products, the best first.</param>
        public static Choices Of(IReadOnlyList<LikelyProduct> found)
        {
            ProductResult[] products = [.. found.Select(product => new ProductResult(product.Id.ToString(), product.Name, product.Group))];

            return new Choices([.. products.Take(AtOnce)], [.. products.Skip(AtOnce)]);
        }
    }

    /// <summary>The search for a product, with what it finds before anything is typed.</summary>
    public sealed record Search(ProductResultsModel Results) : StepModel;

    /// <summary>The form of a new product.</summary>
    public sealed record New(NewProductFormModel Form) : StepModel;
}

/// <summary>
/// The products a search found.
/// </summary>
/// <param name="Products">The products, the best first.</param>
/// <param name="Message">What to say about them.</param>
public sealed record ProductResultsModel(IReadOnlyList<ProductResult> Products, string Message)
{
    /// <summary>The most products that are listed.</summary>
    public const int Most = 20;

    /// <summary>What a search found.</summary>
    /// <param name="asked">What was typed.</param>
    /// <param name="found">The products, at most one more than are listed.</param>
    /// <param name="none">What to say when there are none to begin with.</param>
    public static ProductResultsModel Of(string asked, IReadOnlyList<ProductResult> found, string none) => new(
        [.. found.Take(Most)],
        found.Count switch
        {
            0 when asked.Length == 0 => none,
            0 => $"No product has \u201c{asked}\u201d in its name.",
            1 => "1 product",
            > Most => string.Create(CultureInfo.InvariantCulture, $"The first {Most} products. Type more of the name to find another."),
            int count => string.Create(CultureInfo.InvariantCulture, $"{count} products")
        });
}

/// <summary>
/// A product a search found.
/// </summary>
/// <param name="Value">What choosing it sends: the product's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Group">Its group, or <see langword="null"/> for none.</param>
public sealed record ProductResult(string Value, string Name, string? Group);

/// <summary>
/// The form of a new product.
/// </summary>
/// <param name="Groups">The groups to pick from.</param>
/// <param name="Name">The name that was typed.</param>
/// <param name="Group">The group that was picked.</param>
/// <param name="NewGroup">The group that was typed.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record NewProductFormModel(IReadOnlyList<MnlOption> Groups, string Name, string Group, string NewGroup, FormErrors Errors)
{
    /// <summary>The field with the name.</summary>
    public const string NameField = "name";

    /// <summary>The field with the picked group.</summary>
    public const string GroupField = "group";

    /// <summary>The field with the typed group.</summary>
    public const string NewGroupField = "new-group";

    /// <summary>The form before anything is typed.</summary>
    public static NewProductFormModel Empty(IEnumerable<ProductGroup> groups) =>
        new(OptionsOf(groups), string.Empty, string.Empty, string.Empty, FormErrors.None);

    /// <summary>The form as it was sent.</summary>
    public static NewProductFormModel Of(IEnumerable<ProductGroup> groups, IFormCollection sent, FormErrors errors) =>
        new(OptionsOf(groups), sent[NameField].ToString(), sent[GroupField].ToString(), sent[NewGroupField].ToString(), errors);

    /// <summary>The groups to pick from, by name.</summary>
    public static MnlOption[] OptionsOf(IEnumerable<ProductGroup> groups) =>
        [.. groups.OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase).Select(group => new MnlOption(group.Id.ToString(), group.Name))];
}

/// <summary>
/// An answer that can be taken back.
/// </summary>
/// <param name="Message">What it did.</param>
/// <param name="Item">The item it was for.</param>
/// <param name="Spelling">The spelling that remembers it.</param>
public sealed record UndoAnswerModel(string Message, PurchasedItemId Item, SpellingId Spelling)
{
    /// <summary>The field that says which answer it is.</summary>
    public const string SpellingField = "spelling";

    /// <summary>The attributes of the button.</summary>
    public IReadOnlyDictionary<string, object> Attributes => new Dictionary<string, object>(PurchasesRegion.Send(PurchasesQuery.UndoUrl(Item)))
    {
        ["hx-vals"] = $$"""{"{{SpellingField}}":"{{Spelling}}"}"""
    };
}

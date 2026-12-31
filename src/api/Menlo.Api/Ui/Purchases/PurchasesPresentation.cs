using Menlo.Application.Purchases;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// How purchased items and answers read on a page.
/// </summary>
public static class PurchasesPresentation
{
    /// <summary>What a shop is called when it isn't known.</summary>
    public const string NoShop = "Shop not known";

    /// <summary>What the group of a product without one is called.</summary>
    public const string NoGroup = "No group yet";

    /// <summary>What an item says whose product comes from the searches, so that a mistake is easy to find.</summary>
    public const string MatchedByMenlo = "Matched by Menlo";

    /// <summary>Whether an item says that Menlo matched it.</summary>
    /// <param name="origin">Where its match comes from.</param>
    public static bool IsByMenlo(MatchOrigin? origin) => origin == MatchOrigin.Searches;

    /// <summary>What a member can choose for all items like one that is moved: "Use this for every PNP TOM PRSV at Pick n Pay".</summary>
    /// <param name="text">The item's text, as it was printed.</param>
    /// <param name="shop">The shop, or null when it isn't known.</param>
    public static string ForEvery(string text, string? shop) =>
        $"Use this for every {SpellingText.Of(text)}{(shop is null ? string.Empty : $" at {shop}")}";

    /// <summary>A number of items: "3 items".</summary>
    public static string Items(int count) => count == 1 ? "1 item" : $"{count.ToString(CultureInfo.InvariantCulture)} items";

    /// <summary>A number of products: "3 products".</summary>
    public static string Products(int count) => count == 1 ? "1 product" : $"{count.ToString(CultureInfo.InvariantCulture)} products";

    /// <summary>How many products are in a group: "3 products", or "No products".</summary>
    public static string ProductsIn(int count) => count == 0 ? "No products" : Products(count);

    /// <summary>A number of texts: "3 texts".</summary>
    public static string Texts(int count) => count == 1 ? "1 text" : $"{count.ToString(CultureInfo.InvariantCulture)} texts";

    /// <summary>
    /// How many of a month's items a member sorted: "This month you sorted 40 of 200 items", or null without items.
    /// </summary>
    public static string? Month(MonthCount month) => month.Items == 0
        ? null
        : string.Create(CultureInfo.InvariantCulture, $"This month you sorted {month.Sorted} of {Items(month.Items)}");

    /// <summary>
    /// How often a product was bought: "Bought 16 times", "Bought once, returned once", or "Not bought yet".
    /// </summary>
    public static string Bought(int bought, int returned) => (bought, returned) switch
    {
        (0, 0) => "Not bought yet",
        (_, 0) => $"Bought {Times(bought)}",
        (0, _) => $"Returned {Times(returned)}",
        _ => $"Bought {Times(bought)}, returned {Times(returned)}"
    };

    /// <summary>
    /// What a join of two products does: "12 items and 3 texts go to Paper napkins. Serviettes disappears."
    /// </summary>
    public static string JoinedAfterwards(JoinCounts counts, string gone, string stays) =>
        $"{Items(counts.Items)} and {Texts(counts.Texts)} go to {stays}. {gone} disappears.";

    /// <summary>What a join of two groups does: "12 products go to Pantry. Frozen food disappears."</summary>
    public static string JoinedAfterwards(int products, string gone, string stays) =>
        $"{Products(products)} {(products == 1 ? "goes" : "go")} to {stays}. {gone} disappears.";

    /// <summary>What there is to sort: "8 items to sort", or "Everything is sorted".</summary>
    public static string ToSort(int count) => count == 0 ? "Everything is sorted" : $"{Items(count)} to sort";

    /// <summary>
    /// What an answer did: "Onions, 3 items", and whether a product or group that was typed as new was there already.
    /// </summary>
    public static string Saved(SavedAnswer saved)
    {
        string done = $"{saved.Answer.Name}, {Items(saved.Items)}";
        if (saved.KnownProduct)
        {
            return $"{done}. You already had {saved.Answer.Name}, so it was used.";
        }

        return saved.KnownGroup is { } group ? $"{done}. You already had the group {group}, so it was used." : done;
    }

    /// <summary>
    /// What a receipt whose items don't add up says, such as "Doesn't add up. The items come to R 20.00 more than was paid.", or
    /// null when they do.
    /// </summary>
    /// <param name="difference">How much more the items come to than was paid, less when it is below zero.</param>
    /// <param name="isRefund">Whether the money was paid back.</param>
    public static string? DoesntAddUp(decimal difference, bool isRefund) => difference == 0m
        ? null
        : $"Doesn't add up. The items come to {MoneyFormat.Rand(Math.Abs(difference))} {(difference > 0m ? "more" : "less")} than was paid{(isRefund ? " back" : string.Empty)}.";

    private static string Times(int count) => count switch
    {
        1 => "once",
        2 => "twice",
        _ => string.Create(CultureInfo.InvariantCulture, $"{count} times")
    };
}

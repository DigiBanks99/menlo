using Menlo.Application.Purchases;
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

    /// <summary>A number of items: "3 items".</summary>
    public static string Items(int count) => count == 1 ? "1 item" : $"{count.ToString(CultureInfo.InvariantCulture)} items";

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
}

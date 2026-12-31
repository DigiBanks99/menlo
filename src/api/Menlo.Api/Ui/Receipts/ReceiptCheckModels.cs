using Menlo.Api.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// The page that checks a receipt: the slip's photos beside the payment form filled in from what was read.
/// </summary>
/// <param name="Form">The payment form, filled in from the check, or empty for a receipt that couldn't be read.</param>
/// <param name="Items">The items to correct, beside the form.</param>
/// <param name="Photos">The receipt's photos, in the order they were taken.</param>
/// <param name="CouldntRead">Whether the agent couldn't read the slip at all, so the form starts empty.</param>
/// <param name="Taken">When the photos were sent, such as "27 Nov, 14:05".</param>
/// <param name="BudgetView">The budget view the receipt came from, or null when it was sent without one.</param>
/// <param name="CloseUrl">The address Close goes back to: the budget view the receipt came from, or else the year's budget.</param>
/// <param name="DiscardUrl">Where Discard sends its request.</param>
/// <param name="DiscardConfirm">The question Discard asks before it goes ahead.</param>
public sealed record ReceiptCheckPageModel(
    BudgetPaymentFormModel Form,
    ReceiptItemsModel Items,
    IReadOnlyList<MnlPhoto> Photos,
    bool CouldntRead,
    string Taken,
    string? BudgetView,
    string CloseUrl,
    string DiscardUrl,
    string DiscardConfirm)
{
    /// <summary>What the page says above the form for a receipt that couldn't be read.</summary>
    public const string CouldntReadMessage = "The slip couldn't be read. Type it in from the photos, or discard it.";

    /// <summary>The form as it is now, with what changed of the items beside it.</summary>
    public ReceiptCheckFormModel Around(BudgetPaymentFormModel form) => new(form, Items, Items.IsRedrawn);

    /// <summary>The address of a receipt's check page.</summary>
    public static string Url(int year, Guid id) => $"{ReceiptsQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/{id}";

    /// <summary>Where the form saves the receipt as a payment.</summary>
    public static string SaveUrl(int year, Guid id) => $"{Url(year, id)}/payment";

    /// <summary>Where the form asks for itself again when a choice changes.</summary>
    public static string RefreshUrl(int year, Guid id) => $"{Url(year, id)}/refresh";

    /// <summary>Where the search for an item's product is sent.</summary>
    public static string ProductsUrl(int year, Guid id) => $"{Url(year, id)}/products";

    /// <summary>Where Discard sends its request from the check page.</summary>
    public static string DiscardUrlFor(int year, Guid id) => $"{Url(year, id)}/discard";

    /// <summary>The address of a photo of a receipt, counting from 1.</summary>
    public static string PhotoUrl(int year, Guid id, int position) =>
        $"/api/budgets/{year.ToString(CultureInfo.InvariantCulture)}/receipts/{id}/photos/{position.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The photos of a receipt, each described by its place among them.</summary>
    public static IReadOnlyList<MnlPhoto> PhotosOf(int year, Guid id, int count) =>
    [
        .. Enumerable.Range(1, count).Select(position => new MnlPhoto(
            PhotoUrl(year, id, position),
            $"Photo {position.ToString(CultureInfo.InvariantCulture)} of {count.ToString(CultureInfo.InvariantCulture)}"))
    ];
}

/// <summary>
/// What a refresh or a refused save sends back: the payment form, and what changed of the items beside it.
/// </summary>
/// <param name="Form">The payment form.</param>
/// <param name="Items">The items.</param>
/// <param name="WholeList">Whether the whole list is sent. Otherwise only its summary and Undo are, so nothing that is being
/// typed in the list is lost.</param>
public sealed record ReceiptCheckFormModel(BudgetPaymentFormModel Form, ReceiptItemsModel Items, bool WholeList);

using Menlo.Api.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Shared;
using Menlo.Api.Ui.Statements;
using Menlo.Lib.Receipts.Entities;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// Where the receipts page was opened from, which is in its address so Close can go back to it.
/// </summary>
/// <param name="View">A path in Menlo, such as a budget view, or null for the budget page.</param>
public sealed record ReceiptsQuery(string? View)
{
    /// <summary>The receipts page's address, and the prefix of the receipt actions.</summary>
    public const string Path = "/receipts";

    /// <summary>
    /// Reads the query string. Anything that isn't a path within Menlo is dropped, so Close can never lead to another site.
    /// </summary>
    public static ReceiptsQuery From(HttpRequest request) => new(ReceiptUpload.LocalPath(request.Query["view"].ToString()));

    /// <summary>The address of the receipts page, closing back to a view.</summary>
    public static string Url(string? view) => view is null ? Path : $"{Path}?view={Uri.EscapeDataString(view)}";

    /// <summary>The address Close goes back to.</summary>
    public string CloseUrl => View ?? BudgetQuery.Path;
}

/// <summary>
/// The payments waiting for a member, as the navigation counts them: receipts to check, and statements with rows to
/// decide.
/// </summary>
/// <param name="Receipts">How many receipts there are.</param>
/// <param name="Statements">How many statements there are.</param>
public sealed record ReceiptCountModel(int Receipts, int Statements = 0)
{
    /// <summary>How many there are together.</summary>
    public int Count => Receipts + Statements;

    /// <summary>The count as the badge shows it. Empty while there are none, which hides the badge.</summary>
    public string Text => Count > 0 ? Count.ToString(CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>What the count counts, for people who can't see the badge.</summary>
    public string Label => (Receipts, Statements) switch
    {
        (1, 0) => "receipt waiting to be checked",
        (_, 0) => "receipts waiting to be checked",
        (0, 1) => "statement waiting to be checked",
        (0, _) => "statements waiting to be checked",
        _ => "receipts and statements waiting to be checked"
    };
}

/// <summary>
/// One receipt in the list.
/// </summary>
/// <param name="Id">The receipt's id.</param>
/// <param name="Status">The status as the CSS and tests know it: waiting, reading, ready, or unreadable.</param>
/// <param name="StatusLabel">The status in words: "Waiting", "Reading", "Ready to check" or "Couldn't read".</param>
/// <param name="Tone">The status badge's tone.</param>
/// <param name="Taken">When its photos were sent, such as "27 Nov, 14:05".</param>
/// <param name="Photos">How many photos it holds, such as "2 photos".</param>
/// <param name="DiscardUrl">Where Discard sends its request.</param>
/// <param name="DiscardConfirm">The question Discard asks before it goes ahead.</param>
/// <param name="CheckUrl">Where Check opens the receipt's check page, or null while it is waiting or being read.</param>
public sealed record ReceiptRowModel(
    Guid Id,
    string Status,
    string StatusLabel,
    MnlTone Tone,
    string Taken,
    string Photos,
    string DiscardUrl,
    string DiscardConfirm,
    string? CheckUrl = null)
{
    /// <summary>The row for a receipt in the list.</summary>
    public static ReceiptRowModel From(ReceiptSummaryDto receipt) => new(
        receipt.Id,
        ReceiptsPresentation.StatusKey(receipt.Status),
        ReceiptsPresentation.StatusLabel(receipt.Status),
        ReceiptsPresentation.StatusTone(receipt.Status),
        ReceiptsPresentation.Taken(receipt.TakenAt),
        ReceiptsPresentation.Photos(receipt.Photos),
        DiscardUrlFor(receipt.Year, receipt.Id),
        "Discard this receipt? Its photos are deleted for good.",
        receipt.Status is "ReadyToCheck" or "CouldntRead" ? ReceiptCheckPageModel.Url(receipt.Year, receipt.Id) : null);

    /// <summary>Where a receipt is discarded.</summary>
    public static string DiscardUrlFor(int year, Guid id) =>
        $"{ReceiptsQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/{id}";
}

/// <summary>
/// The list of receipts not yet saved or discarded, which the side rail and the receipts page both show.
/// </summary>
/// <param name="Rows">The receipts, newest first.</param>
public sealed record ReceiptListModel(IReadOnlyList<ReceiptRowModel> Rows)
{
    /// <summary>What the list says while it is empty.</summary>
    public const string EmptyMessage = "No receipts waiting.";

    /// <summary>The list for the receipts.</summary>
    public static ReceiptListModel From(IReadOnlyList<ReceiptSummaryDto> receipts) =>
        new([.. receipts.Select(ReceiptRowModel.From)]);
}

/// <summary>
/// The form that sends photos of a slip.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="BudgetView">The budget view it is sent from, which the receipt keeps so closing it can go back there.</param>
/// <param name="Sent">What to say after a receipt was sent, or null.</param>
/// <param name="Errors">What is wrong with what was sent.</param>
public sealed record ReceiptUploadFormModel(string Action, string BudgetView, string? Sent, FormErrors Errors)
{
    /// <summary>The id of the form's element, which it swaps.</summary>
    public const string Id = "receipt-upload-form";

    /// <summary>What to say once a receipt has been sent.</summary>
    public const string SentMessage = "Reading the slip… You can close this.";

    /// <summary>The most photos one receipt holds.</summary>
    public const int MaxPhotos = Receipt.MaxPhotos;

    /// <summary>The address that sends a receipt for a year.</summary>
    public static string ActionUrl(int year) => $"{ReceiptsQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>An empty form for a year, sent from a budget view.</summary>
    public static ReceiptUploadFormModel Blank(int year, string budgetView) =>
        new(ActionUrl(year), budgetView, null, FormErrors.None);

    /// <summary>The same form, after a receipt was sent.</summary>
    public ReceiptUploadFormModel AfterSending() => this with { Sent = SentMessage, Errors = FormErrors.None };

    /// <summary>The same form, with what was wrong.</summary>
    public ReceiptUploadFormModel Refused(FormErrors errors) => this with { Sent = null, Errors = errors };
}

/// <summary>
/// The Payments section of the budget's side rail.
/// </summary>
/// <param name="Upload">The form that sends a photo.</param>
/// <param name="List">The receipts waiting to be checked.</param>
/// <param name="AllReceiptsUrl">The address of the receipts page, which Close brings back to this budget view.</param>
/// <param name="Statements">The statements with rows to decide.</param>
/// <param name="ImportUrl">The address of the statements page, which Close brings back to this budget view.</param>
/// <param name="NotFoundUrl">The address of the year's planned lines with no payment, which Close brings back here too.</param>
public sealed record ReceiptRailModel(
    ReceiptUploadFormModel Upload,
    ReceiptListModel List,
    string AllReceiptsUrl,
    IReadOnlyList<StatementListItemModel> Statements,
    string ImportUrl,
    string NotFoundUrl)
{
    /// <summary>The section for a year's budget view, with the receipts and statements waiting.</summary>
    public static ReceiptRailModel For(int year, string budgetView, ReceiptListModel list, IReadOnlyList<StatementListItemModel> statements) => new(
        ReceiptUploadFormModel.Blank(year, budgetView),
        list,
        ReceiptsQuery.Url(budgetView),
        statements,
        StatementsUrls.List(budgetView),
        StatementsUrls.NotFound(year, budgetView));
}

/// <summary>
/// The receipts page's view model.
/// </summary>
/// <param name="List">Every receipt not yet saved or discarded.</param>
/// <param name="Count">How many there are, shown beside the heading.</param>
/// <param name="CloseUrl">The address Close goes back to.</param>
public sealed record ReceiptsPageModel(ReceiptListModel List, ReceiptCountModel Count, string CloseUrl)
{
    /// <summary>The page for the receipts, closing back to where it was opened from.</summary>
    public static ReceiptsPageModel For(IReadOnlyList<ReceiptSummaryDto> receipts, ReceiptsQuery query) =>
        new(ReceiptListModel.From(receipts), new ReceiptCountModel(receipts.Count), query.CloseUrl);
}

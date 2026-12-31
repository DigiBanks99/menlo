using Menlo.Api.Receipts;
using Menlo.Api.Ui.Purchases;
using Menlo.Lib.Budget;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// How receipts read on a page: their status in words and tone, and when they were taken.
/// </summary>
public static class ReceiptsPresentation
{
    /// <summary>The status as a lower-case key for the CSS and for tests.</summary>
    public static string StatusKey(string status) => status switch
    {
        "Waiting" => "waiting",
        "Reading" => "reading",
        "ReadyToCheck" => "ready",
        _ => "unreadable"
    };

    /// <summary>The status in words.</summary>
    public static string StatusLabel(string status) => status switch
    {
        "Waiting" => "Waiting",
        "Reading" => "Reading",
        "ReadyToCheck" => "Ready to check",
        _ => "Couldn't read"
    };

    /// <summary>The tone of a status's badge: Ready is a success, Couldn't read a warning, the others neutral or informative.</summary>
    public static MnlTone StatusTone(string status) => status switch
    {
        "Waiting" => MnlTone.Neutral,
        "Reading" => MnlTone.Info,
        "ReadyToCheck" => MnlTone.Success,
        _ => MnlTone.Warning
    };

    /// <summary>When the photos were sent, in South African time: "27 Nov, 14:05".</summary>
    public static string Taken(DateTimeOffset takenAt) =>
        TimeZoneInfo.ConvertTime(takenAt, BudgetCalendar.Zone).ToString("d MMM, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>How many photos a receipt holds.</summary>
    public static string Photos(int count) => count == 1 ? "1 photo" : $"{count.ToString(CultureInfo.InvariantCulture)} photos";

    /// <summary>
    /// What the form says when a discount was shared over its splits, or null when none was, or when there is only one split
    /// to take it off.
    /// </summary>
    public static string? SharedDiscount(ReceiptCheckDto check) => check is { SharedDiscount: { } shared, Payment.Splits.Count: > 1 }
        ? check.Discounts.Count == 1
            ? $"The discount of {MoneyFormat.Rand(shared)} is shared over the splits"
            : $"The discounts of {MoneyFormat.Rand(shared)} are shared over the splits"
        : null;

    /// <summary>
    /// What the items come to: "6 items", or "6 items, R 15.00 less than was paid" when they don't add up.
    /// </summary>
    /// <param name="count">How many items there are.</param>
    /// <param name="difference">How much more they come to than was paid, less when it is below zero.</param>
    /// <param name="isRefund">Whether the money was paid back.</param>
    public static string ItemsSummary(int count, decimal difference, bool isRefund)
    {
        string items = count == 0 ? "No items" : PurchasesPresentation.Items(count);

        return difference == 0m
            ? items
            : $"{items}, {MoneyFormat.Rand(Math.Abs(difference))} {(difference > 0m ? "more" : "less")} than was paid{(isRefund ? " back" : string.Empty)}";
    }
}

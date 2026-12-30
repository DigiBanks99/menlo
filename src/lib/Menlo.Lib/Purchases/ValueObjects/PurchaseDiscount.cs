using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// A discount on everything that was bought, not on one item.
/// </summary>
/// <param name="Text">What the receipt calls it, or <see langword="null"/> when that isn't known.</param>
/// <param name="Amount">How much was taken off, as a positive amount.</param>
public sealed record PurchaseDiscount(string? Text, Money Amount);

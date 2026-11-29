using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a member gives to record a payment.
/// </summary>
/// <param name="Kind">Whether it is an expense payment, an income payment or a refund.</param>
/// <param name="Date">The date of the payment. Its year picks the budget it belongs to.</param>
/// <param name="Amount">The payment's amount, in rands.</param>
/// <param name="Member">The one household member who made or received it.</param>
/// <param name="Note">An optional note, such as the merchant.</param>
/// <param name="Splits">One or more splits that add up to the amount.</param>
public sealed record NewPayment(
    PaymentKind? Kind,
    DateOnly Date,
    Money Amount,
    UserId Member,
    string? Note,
    IReadOnlyList<NewPaymentSplit> Splits);

/// <summary>
/// What a member gives to split a payment: an amount on a budget line, or on a lowest-level category when no line fits
/// yet. Exactly one of <paramref name="LineId"/> and <paramref name="CategoryId"/> is given.
/// </summary>
/// <param name="LineId">The budget line the amount is for.</param>
/// <param name="CategoryId">The lowest-level category the amount is for, as an unsorted split.</param>
/// <param name="Amount">The split's amount, in rands.</param>
public sealed record NewPaymentSplit(LineId? LineId, CategoryId? CategoryId, Money Amount);

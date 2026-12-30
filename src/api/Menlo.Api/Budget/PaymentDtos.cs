using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Budget;

/// <summary>
/// The body of <c>POST /api/budgets/{year}/payments</c>: money the household paid, received or got back on one date,
/// and what it was for.
/// </summary>
/// <param name="Kind">Whether it is an expense payment, an income payment or a refund.</param>
/// <param name="Date">The date of the payment. Its year must be the budget's year.</param>
/// <param name="Amount">The payment's amount in rands, above R0. It is the sum of the splits.</param>
/// <param name="MemberId">The household member who made or received it. Left out, it is the signed-in member.</param>
/// <param name="Note">An optional note, such as the merchant, at most 500 characters.</param>
/// <param name="Splits">One or more splits that add up to the amount.</param>
/// <param name="SaveAnyway">Saves although another payment of the same kind and amount is already recorded on the date.</param>
public sealed record RecordPaymentRequest(
    PaymentKind? Kind,
    DateOnly Date,
    decimal Amount,
    Guid? MemberId,
    string? Note,
    IReadOnlyList<PaymentSplitRequest>? Splits,
    bool SaveAnyway = false);

/// <summary>
/// The body of <c>PUT /api/budgets/{year}/payments/{id}</c>: what the payment should be now. Every field can change. A
/// date in another year moves the payment to that year's budget, and the splits must then be on that year's lines.
/// </summary>
/// <param name="Kind">Whether it is an expense payment, an income payment or a refund.</param>
/// <param name="Date">The date of the payment.</param>
/// <param name="Amount">The payment's amount in rands, above R0. With one split, the split follows it.</param>
/// <param name="MemberId">The household member who made or received it. Left out, it stays as it was.</param>
/// <param name="Note">An optional note, such as the merchant, at most 500 characters.</param>
/// <param name="Splits">One or more splits that add up to the amount.</param>
/// <param name="SaveAnyway">Saves although another payment of the same kind and amount is already recorded on the new
/// date.</param>
public sealed record ChangePaymentRequest(
    PaymentKind? Kind,
    DateOnly Date,
    decimal Amount,
    Guid? MemberId,
    string? Note,
    IReadOnlyList<PaymentSplitRequest>? Splits,
    bool SaveAnyway = false);

/// <summary>
/// The body of <c>PUT /api/budgets/{year}/payments/{id}/splits/{splitId}</c>: the line to sort an unsorted split onto.
/// </summary>
/// <param name="LineId">A line in the category the split is on.</param>
public sealed record SortSplitRequest(Guid LineId);

/// <summary>
/// One split of a payment: an amount on a budget line, or on a lowest-level category when no line fits yet. Exactly
/// one of <paramref name="LineId"/> and <paramref name="CategoryId"/> is given.
/// </summary>
/// <param name="LineId">The budget line the amount is for.</param>
/// <param name="CategoryId">The lowest-level category the amount is for, as an unsorted split.</param>
/// <param name="Amount">The split's amount in rands, above R0.</param>
public sealed record PaymentSplitRequest(Guid? LineId, Guid? CategoryId, decimal Amount);

/// <summary>
/// A recorded payment.
/// </summary>
/// <param name="Id">The payment's ID.</param>
/// <param name="Kind">Whether it is an expense payment, an income payment or a refund.</param>
/// <param name="Date">Its date.</param>
/// <param name="Amount">Its amount in rands. R0 only for Nothing this month.</param>
/// <param name="MemberId">The member who made or received it.</param>
/// <param name="Note">Its note, or <see langword="null"/> when it has none.</param>
/// <param name="IsNothingThisMonth">Whether it says nothing was paid on a line in a month.</param>
/// <param name="Splits">Its splits.</param>
public sealed record PaymentDto(
    Guid Id,
    PaymentKind Kind,
    DateOnly Date,
    decimal Amount,
    Guid MemberId,
    string? Note,
    bool IsNothingThisMonth,
    IReadOnlyList<PaymentSplitDto> Splits);

/// <summary>
/// A split of a recorded payment.
/// </summary>
/// <param name="Id">The split's ID.</param>
/// <param name="LineId">The line it is on, or <see langword="null"/> for an unsorted split.</param>
/// <param name="CategoryId">The category an unsorted split is on, or <see langword="null"/> for a split on a line.</param>
/// <param name="Amount">Its amount in rands.</param>
public sealed record PaymentSplitDto(Guid Id, Guid? LineId, Guid? CategoryId, decimal Amount);

/// <summary>
/// A payment's share in a line's or a category's month: the payment and the one split of it that is there.
/// </summary>
/// <param name="PaymentId">The payment's ID.</param>
/// <param name="Date">Its date.</param>
/// <param name="Note">Its note, or <see langword="null"/> when it has none.</param>
/// <param name="MemberId">The member who made or received it.</param>
/// <param name="Kind">Whether it is an expense payment, an income payment or a refund.</param>
/// <param name="LineId">The line the split is on, or <see langword="null"/> for an unsorted split.</param>
/// <param name="SplitAmount">The split's amount in rands.</param>
/// <param name="PaymentAmount">The whole payment's amount in rands.</param>
/// <param name="IsUnsorted">Whether the split is on a category because no line fits yet.</param>
/// <param name="IsNothingThisMonth">Whether the payment says nothing was paid on the line in the month.</param>
/// <param name="SplitId">The split's ID, which sorting an unsorted split names.</param>
/// <param name="Purchase">What was bought with the whole payment, or <see langword="null"/> when its items aren't known.</param>
public sealed record MonthPaymentDto(
    Guid PaymentId,
    DateOnly Date,
    string? Note,
    Guid MemberId,
    PaymentKind Kind,
    Guid? LineId,
    decimal SplitAmount,
    decimal PaymentAmount,
    bool IsUnsorted,
    bool IsNothingThisMonth,
    Guid SplitId,
    PaymentPurchaseDto? Purchase);

/// <summary>
/// How much was bought with a payment.
/// </summary>
/// <param name="Id">The purchase's ID.</param>
/// <param name="Items">How many items it has.</param>
/// <param name="Difference">How much more the items come to than was paid, in rands, less when it is below zero, or 0 when they
/// add up.</param>
public sealed record PaymentPurchaseDto(Guid Id, int Items, decimal Difference);

/// <summary>
/// What the payment form fills in.
/// </summary>
/// <param name="MemberId">The member to fill in.</param>
/// <param name="MatchedLineId">The line matched from the note, or <see langword="null"/> for no match.</param>
/// <param name="MatchedNote">The note of the payment the line was picked from, as it was written, or
/// <see langword="null"/> for no match.</param>
public sealed record PaymentDefaultsDto(Guid MemberId, Guid? MatchedLineId, string? MatchedNote);

/// <summary>
/// The payment a possible duplicate matches, in the 409 answer.
/// </summary>
/// <param name="PaymentId">The matching payment's ID.</param>
/// <param name="RecordedBy">The member who recorded it, from its audit stamp, or <see langword="null"/> when unknown.</param>
/// <param name="Amount">Its amount in rands.</param>
/// <param name="Date">Its date.</param>
/// <param name="LineId">The line of its largest split on a line, or <see langword="null"/> when it is unsorted.</param>
public sealed record PossibleDuplicateDto(Guid PaymentId, Guid? RecordedBy, decimal Amount, DateOnly Date, Guid? LineId);

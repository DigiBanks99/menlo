using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Errors;

/// <summary>
/// Base class for payment domain errors.
/// </summary>
/// <param name="code">Machine-readable error code.</param>
/// <param name="message">Human-readable error message.</param>
public class PaymentError(string code, string message) : Error(code, message);

/// <summary>
/// Error indicating a payment has no kind, or one that is not an expense payment, an income payment or a refund.
/// </summary>
public sealed class InvalidPaymentKindError()
    : PaymentError("Payment.InvalidKind", "A payment is an expense payment, an income payment or a refund.");

/// <summary>
/// Error indicating a payment's amount, or a split's, is not above zero or not in rands. Only Nothing this month is R0.
/// </summary>
public sealed class InvalidPaymentAmountError()
    : PaymentError("Payment.InvalidAmount", "A payment and each of its splits are an amount above R0, in rands.");

/// <summary>
/// Error indicating a note longer than <see cref="Payment.MaxNoteLength"/> characters.
/// </summary>
public sealed class InvalidPaymentNoteError()
    : PaymentError("Payment.InvalidNote", $"A payment's note is at most {Payment.MaxNoteLength} characters.");

/// <summary>
/// Error indicating a payment's date is in another year than the budget it was recorded on. A payment belongs to the
/// budget of its date's year.
/// </summary>
/// <param name="year">The year of the budget.</param>
public sealed class PaymentDateNotInBudgetYearError(int year)
    : PaymentError("Payment.DateNotInBudgetYear", $"A payment recorded on the {year} budget is dated in {year}.")
{
    /// <summary>
    /// Gets the year of the budget.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating a payment has no splits.
/// </summary>
public sealed class PaymentNeedsSplitsError()
    : PaymentError("Payment.NeedsSplits", "A payment has at least one split.");

/// <summary>
/// Error indicating a split is not on exactly one of a line and a category.
/// </summary>
public sealed class InvalidSplitTargetError()
    : PaymentError("Payment.InvalidSplitTarget", "A split is on exactly one of a budget line and a category.");

/// <summary>
/// Error indicating the splits don't add up to the payment's amount.
/// </summary>
/// <param name="amount">The payment's amount.</param>
/// <param name="splitsTotal">What the splits add up to.</param>
public sealed class SplitsDoNotAddUpError(decimal amount, decimal splitsTotal)
    : PaymentError("Payment.SplitsDoNotAddUp", "A payment's splits add up to its amount.")
{
    /// <summary>
    /// Gets the payment's amount.
    /// </summary>
    public decimal Amount { get; } = amount;

    /// <summary>
    /// Gets what the splits add up to.
    /// </summary>
    public decimal SplitsTotal { get; } = splitsTotal;
}

/// <summary>
/// Error indicating a split's line isn't in the payment's budget year.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class PaymentLineNotFoundError(LineId lineId)
    : PaymentError("Payment.LineNotFound", "The payment's budget year has no such line.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating an unsorted split's category isn't in the payment's budget year.
/// </summary>
/// <param name="categoryId">The category given.</param>
public sealed class PaymentCategoryNotFoundError(CategoryId categoryId)
    : PaymentError("Payment.CategoryNotFound", "The payment's budget year has no such category.")
{
    /// <summary>
    /// Gets the category given.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating a split was put on a line that takes no payments, such as a payslip line.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class LineTakesNoPaymentsError(LineId lineId)
    : PaymentError("Payment.LineTakesNoPayments", "That budget line takes no payments.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a split is on a line of the wrong direction: expense payments and refunds go on expense lines,
/// income payments on income lines.
/// </summary>
/// <param name="lineId">The line given.</param>
/// <param name="kind">The payment's kind.</param>
public sealed class PaymentKindDoesNotSuitLineError(LineId lineId, PaymentKind kind)
    : PaymentError("Payment.KindDoesNotSuitLine", "Expense payments and refunds go on expense lines, and income payments on income lines.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;

    /// <summary>
    /// Gets the payment's kind.
    /// </summary>
    public PaymentKind Kind { get; } = kind;
}

/// <summary>
/// Error indicating an unsorted split's category has subcategories. Unsorted splits go on the lowest level.
/// </summary>
/// <param name="categoryId">The category given.</param>
public sealed class UnsortedCategoryNotLowestLevelError(CategoryId categoryId)
    : PaymentError("Payment.UnsortedCategoryNotLowestLevel", "An unsorted split goes on a category without subcategories.")
{
    /// <summary>
    /// Gets the category given.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating an unsorted split's category holds lines of the other direction and none of the payment's own.
/// </summary>
/// <param name="categoryId">The category given.</param>
/// <param name="kind">The payment's kind.</param>
public sealed class UnsortedCategoryKindMismatchError(CategoryId categoryId, PaymentKind kind)
    : PaymentError("Payment.UnsortedCategoryKindMismatch", "An unsorted split goes on a category that holds lines of the payment's kind.")
{
    /// <summary>
    /// Gets the category given.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;

    /// <summary>
    /// Gets the payment's kind.
    /// </summary>
    public PaymentKind Kind { get; } = kind;
}

/// <summary>
/// Error indicating a month that isn't one of the twelve.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class InvalidPaymentMonthError(int month)
    : PaymentError("Payment.InvalidMonth", $"{month} isn't a month from 1 to 12.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating Nothing this month was picked for a line and month that already has a payment on it. It is only
/// for a line with nothing recorded in the month.
/// </summary>
/// <param name="lineId">The line given.</param>
/// <param name="month">The month given.</param>
public sealed class NothingThisMonthNotAllowedError(LineId lineId, int month)
    : PaymentError("Payment.NothingThisMonthNotAllowed", "Something is already recorded on that line this month.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;

    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating the member a payment is for hasn't signed in, so isn't a household member.
/// </summary>
/// <param name="memberId">The member given.</param>
public sealed class PaymentMemberNotAMemberError(Guid memberId)
    : PaymentError("Payment.MemberNotAMember", "A payment is made or received by a member who has signed in.")
{
    /// <summary>
    /// Gets the member given.
    /// </summary>
    public Guid MemberId { get; } = memberId;
}

/// <summary>
/// Error indicating the budget has no such payment.
/// </summary>
/// <param name="paymentId">The payment given.</param>
public sealed class PaymentNotFoundError(PaymentId paymentId)
    : PaymentError("Payment.NotFound", "The year's budget has no such payment.")
{
    /// <summary>
    /// Gets the payment given.
    /// </summary>
    public PaymentId PaymentId { get; } = paymentId;
}

/// <summary>
/// Error indicating the payment has no such split.
/// </summary>
/// <param name="splitId">The split given.</param>
public sealed class PaymentSplitNotFoundError(PaymentSplitId splitId)
    : PaymentError("Payment.SplitNotFound", "The payment has no such split.")
{
    /// <summary>
    /// Gets the split given.
    /// </summary>
    public PaymentSplitId SplitId { get; } = splitId;
}

/// <summary>
/// Error indicating a change to Nothing this month. It says nothing was paid, so it can only be removed.
/// </summary>
public sealed class NothingThisMonthCannotBeChangedError()
    : PaymentError("Payment.NothingThisMonthCannotBeChanged", "Nothing this month can only be removed, not changed.");

/// <summary>
/// Error indicating a payment was moved to a year that has no budget.
/// </summary>
/// <param name="year">The year of the new date.</param>
public sealed class PaymentYearHasNoBudgetError(int year)
    : PaymentError("Payment.YearHasNoBudget", $"There is no budget for {year}, so the payment can't be dated in it.")
{
    /// <summary>
    /// Gets the year of the new date.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating a split being sorted is already on a line.
/// </summary>
/// <param name="splitId">The split given.</param>
public sealed class SplitAlreadySortedError(PaymentSplitId splitId)
    : PaymentError("Payment.SplitAlreadySorted", "Only an unsorted split can be sorted onto a line.")
{
    /// <summary>
    /// Gets the split given.
    /// </summary>
    public PaymentSplitId SplitId { get; } = splitId;
}

/// <summary>
/// Error indicating an unsorted split was sorted onto a line outside its category.
/// </summary>
/// <param name="lineId">The line given.</param>
/// <param name="categoryId">The category the split is on.</param>
public sealed class SortLineNotInCategoryError(LineId lineId, CategoryId categoryId)
    : PaymentError("Payment.SortLineNotInCategory", "An unsorted split is sorted onto a line in its own category.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;

    /// <summary>
    /// Gets the category the split is on.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating another payment of the same kind and amount is already recorded on the date. It is a warning: the
/// member can save anyway.
/// </summary>
/// <param name="paymentId">The payment that matches.</param>
/// <param name="recordedBy">The member who recorded it, from its audit stamp, or <see langword="null"/> when unknown.</param>
/// <param name="amount">Its amount.</param>
/// <param name="date">Its date.</param>
/// <param name="lineId">The line of its largest split on a line, or <see langword="null"/> when it is unsorted.</param>
public sealed class PossibleDuplicatePaymentError(PaymentId paymentId, UserId? recordedBy, decimal amount, DateOnly date, LineId? lineId)
    : PaymentError("Payment.PossibleDuplicate", "A payment of the same kind and amount is already recorded on that date.")
{
    /// <summary>
    /// Gets the payment that matches.
    /// </summary>
    public PaymentId PaymentId { get; } = paymentId;

    /// <summary>
    /// Gets the member who recorded it, from its audit stamp, or <see langword="null"/> when unknown.
    /// </summary>
    public UserId? RecordedBy { get; } = recordedBy;

    /// <summary>
    /// Gets its amount.
    /// </summary>
    public decimal Amount { get; } = amount;

    /// <summary>
    /// Gets its date.
    /// </summary>
    public DateOnly Date { get; } = date;

    /// <summary>
    /// Gets the line of its largest split on a line, or <see langword="null"/> when it is unsorted.
    /// </summary>
    public LineId? LineId { get; } = lineId;
}

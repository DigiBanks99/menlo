using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Part of a payment: an amount on a budget line, or on a lowest-level category when no line fits yet (an unsorted
/// split). A split is part of its payment and is only changed through it.
/// </summary>
public sealed class PaymentSplit : IEntity<PaymentSplitId>
{
    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private PaymentSplit(PaymentSplitId id, PaymentId paymentId, LineId? lineId, CategoryId? categoryId, Money amount)
    {
        Id = id;
        PaymentId = paymentId;
        LineId = lineId;
        CategoryId = categoryId;
        Amount = amount;
    }

    /// <summary>
    /// Gets the unique identifier for this split.
    /// </summary>
    public PaymentSplitId Id { get; }

    /// <summary>
    /// Gets the ID of the payment this split belongs to.
    /// </summary>
    public PaymentId PaymentId { get; }

    /// <summary>
    /// Gets the ID of the budget line the amount is for, or <see langword="null"/> for an unsorted split.
    /// </summary>
    public LineId? LineId { get; private set; }

    /// <summary>
    /// Gets the ID of the lowest-level category an unsorted split is on, or <see langword="null"/> for a split on a
    /// line.
    /// </summary>
    public CategoryId? CategoryId { get; private set; }

    /// <summary>
    /// Gets the split's amount.
    /// </summary>
    public Money Amount { get; }

    /// <summary>
    /// Gets whether this split is on a category because no line fits yet.
    /// </summary>
    public bool IsUnsorted => LineId is null;

    /// <summary>
    /// Puts an unsorted split on a line. Only the payment calls this, once it has checked its rules.
    /// </summary>
    internal void MoveToLine(LineId lineId)
    {
        LineId = lineId;
        CategoryId = null;
    }

    /// <summary>
    /// Makes a split of a payment. Only the payment calls this, once it has checked its rules.
    /// </summary>
    internal static PaymentSplit Create(PaymentId paymentId, LineId? lineId, CategoryId? categoryId, Money amount) =>
        new(PaymentSplitId.NewId(), paymentId, lineId, categoryId, amount);
}

using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a payment is changed, or one of its unsorted splits is sorted onto a line.
/// </summary>
/// <param name="BudgetId">The ID of the budget the payment belongs to now.</param>
/// <param name="PaymentId">The ID of the payment.</param>
/// <param name="Kind">What the payment is.</param>
/// <param name="Date">The payment's date.</param>
/// <param name="Amount">The payment's amount.</param>
public sealed record PaymentChangedEvent(BudgetId BudgetId, PaymentId PaymentId, PaymentKind Kind, DateOnly Date, Money Amount)
    : IDomainEvent;

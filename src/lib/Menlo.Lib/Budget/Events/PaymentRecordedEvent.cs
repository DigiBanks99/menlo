using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a payment is recorded, including Nothing this month.
/// </summary>
/// <param name="BudgetId">The ID of the budget the payment belongs to.</param>
/// <param name="PaymentId">The ID of the new payment.</param>
/// <param name="Kind">What the payment is.</param>
/// <param name="Date">The payment's date.</param>
/// <param name="Amount">The payment's amount.</param>
public sealed record PaymentRecordedEvent(BudgetId BudgetId, PaymentId PaymentId, PaymentKind Kind, DateOnly Date, Money Amount)
    : IDomainEvent;

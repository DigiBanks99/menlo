using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a payment is removed, for good.
/// </summary>
/// <param name="BudgetId">The ID of the budget the payment belonged to.</param>
/// <param name="PaymentId">The ID of the payment.</param>
public sealed record PaymentRemovedEvent(BudgetId BudgetId, PaymentId PaymentId) : IDomainEvent;

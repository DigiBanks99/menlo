using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a budget is deleted as a whole.
/// </summary>
/// <param name="BudgetId">The ID of the deleted budget.</param>
/// <param name="Year">The calendar year the budget covered.</param>
public sealed record BudgetDeletedEvent(BudgetId BudgetId, int Year) : IDomainEvent;

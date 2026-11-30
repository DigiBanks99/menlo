using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a budget is made by copying the year before it.
/// </summary>
/// <param name="BudgetId">The ID of the new budget.</param>
/// <param name="Year">The calendar year the new budget covers.</param>
/// <param name="CopiedFromBudgetId">The ID of the budget it was copied from, of the year before.</param>
public sealed record BudgetCopiedEvent(BudgetId BudgetId, int Year, BudgetId CopiedFromBudgetId) : IDomainEvent;

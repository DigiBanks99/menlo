using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a category is removed from a budget.
/// </summary>
/// <param name="BudgetId">The ID of the budget the category belonged to.</param>
/// <param name="CategoryId">The ID of the removed category.</param>
public sealed record CategoryRemovedEvent(BudgetId BudgetId, CategoryId CategoryId) : IDomainEvent;

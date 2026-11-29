using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a category in a budget gets a new name.
/// </summary>
/// <param name="BudgetId">The ID of the budget the category belongs to.</param>
/// <param name="CategoryId">The ID of the category, which stays the same.</param>
/// <param name="Name">The category's new name.</param>
public sealed record CategoryRenamedEvent(BudgetId BudgetId, CategoryId CategoryId, string Name) : IDomainEvent;

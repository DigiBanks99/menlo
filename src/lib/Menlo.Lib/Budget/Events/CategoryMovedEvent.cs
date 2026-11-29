using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a category in a budget is moved under another category, or to the top level.
/// </summary>
/// <param name="BudgetId">The ID of the budget the category belongs to.</param>
/// <param name="CategoryId">The ID of the category, which stays the same.</param>
/// <param name="ParentId">The ID of the category it now sits under, or <see langword="null"/> for the top level.</param>
public sealed record CategoryMovedEvent(BudgetId BudgetId, CategoryId CategoryId, CategoryId? ParentId) : IDomainEvent;

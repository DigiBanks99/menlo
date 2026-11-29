using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a line is removed from a budget.
/// </summary>
/// <param name="BudgetId">The ID of the budget the line belonged to.</param>
/// <param name="LineId">The ID of the removed line.</param>
/// <param name="CategoryId">The ID of the category the line sat in.</param>
/// <param name="Name">The line's name.</param>
public sealed record LineRemovedEvent(BudgetId BudgetId, LineId LineId, CategoryId CategoryId, string Name) : IDomainEvent;

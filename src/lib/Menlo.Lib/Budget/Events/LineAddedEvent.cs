using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a line is added to a budget.
/// </summary>
/// <param name="BudgetId">The ID of the budget the line belongs to.</param>
/// <param name="LineId">The ID of the new line.</param>
/// <param name="CategoryId">The ID of the category the line sits in.</param>
/// <param name="Name">The line's name.</param>
public sealed record LineAddedEvent(BudgetId BudgetId, LineId LineId, CategoryId CategoryId, string Name) : IDomainEvent;

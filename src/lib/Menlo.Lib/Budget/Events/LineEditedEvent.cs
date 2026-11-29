using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a line's name, type, payers, beneficiary, can-be-cut flag or category is changed.
/// </summary>
/// <param name="BudgetId">The ID of the budget the line belongs to.</param>
/// <param name="LineId">The ID of the line.</param>
/// <param name="CategoryId">The ID of the category the line sits in now.</param>
/// <param name="Name">The line's name now.</param>
/// <param name="Moved">Whether the line moved to another category.</param>
public sealed record LineEditedEvent(BudgetId BudgetId, LineId LineId, CategoryId CategoryId, string Name, bool Moved) : IDomainEvent;

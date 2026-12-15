using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when a line's percentage is set, changed or cleared.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="LineId">The percentage line.</param>
/// <param name="Percentage">The new percentage, or <see langword="null"/> when it was cleared.</param>
public sealed record LinePercentageChangedEvent(BudgetId BudgetId, LineId LineId, Percentage? Percentage)
    : IDomainEvent;

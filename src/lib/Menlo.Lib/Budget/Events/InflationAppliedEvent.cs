using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when lines that followed inflation at year copy are planned again with another figure.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="Percent">The inflation, or <see langword="null"/> when there is no figure any more.</param>
/// <param name="LineIds">The lines raised again.</param>
public sealed record InflationAppliedEvent(BudgetId BudgetId, decimal? Percent, IReadOnlyList<LineId> LineIds) : IDomainEvent;

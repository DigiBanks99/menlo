using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when the home loan is planned again because the household's interest rates changed.
/// </summary>
/// <param name="BudgetId">The ID of the budget the home loan belongs to.</param>
/// <param name="HomeLoanId">The ID of the home loan.</param>
public sealed record HomeLoanRatesChangedEvent(BudgetId BudgetId, HomeLoanId HomeLoanId) : IDomainEvent;

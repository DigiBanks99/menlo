using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when the tax rate of a payslip's tax line is set, changed or cleared.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="LineId">The tax line.</param>
/// <param name="TaxRate">The new rate, or <see langword="null"/> when it was cleared.</param>
public sealed record LineTaxRateChangedEvent(BudgetId BudgetId, LineId LineId, decimal? TaxRate)
    : IDomainEvent;

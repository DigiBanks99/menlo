using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when a payslip gets a known tax, or another one for the same month.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="PayslipId">The payslip.</param>
/// <param name="LineId">The tax line worked out from it.</param>
/// <param name="Month">The month it is from: 1 to 12, or 0 for December of the year before.</param>
public sealed record PayslipKnownTaxSetEvent(BudgetId BudgetId, PayslipId PayslipId, LineId LineId, int Month) : IDomainEvent;

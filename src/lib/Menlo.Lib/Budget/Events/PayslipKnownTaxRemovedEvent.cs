using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when a known tax is removed from a payslip.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="PayslipId">The payslip.</param>
/// <param name="LineId">The tax line that was worked out from it.</param>
/// <param name="Month">The month it was from: 1 to 12, or 0 for December of the year before.</param>
public sealed record PayslipKnownTaxRemovedEvent(BudgetId BudgetId, PayslipId PayslipId, LineId LineId, int Month) : IDomainEvent;

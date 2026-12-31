using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when a real hourly rate is typed for a month of a payslip.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="PayslipId">The payslip.</param>
/// <param name="Month">The month it counts from: 1 to 12, or 0 for December of the year before.</param>
public sealed record PayslipHourlyRateTypedEvent(BudgetId BudgetId, PayslipId PayslipId, int Month) : IDomainEvent;

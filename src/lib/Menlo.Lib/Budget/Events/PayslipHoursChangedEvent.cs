using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when the hours that are paid in a payslip's months are saved.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="PayslipId">The payslip.</param>
public sealed record PayslipHoursChangedEvent(BudgetId BudgetId, PayslipId PayslipId) : IDomainEvent;

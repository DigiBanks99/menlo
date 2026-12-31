using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when a payslip's pay stops being worked out from an hourly rate.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="PayslipId">The payslip.</param>
public sealed record PayslipHourlyPayStoppedEvent(BudgetId BudgetId, PayslipId PayslipId) : IDomainEvent;

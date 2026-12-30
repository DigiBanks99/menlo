using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when a payslip's pay is no longer worked out from a package.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="PayslipId">The payslip.</param>
public sealed record PayslipPackageStoppedEvent(BudgetId BudgetId, PayslipId PayslipId) : IDomainEvent;

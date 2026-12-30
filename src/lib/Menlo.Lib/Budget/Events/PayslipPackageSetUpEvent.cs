using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Raised when a payslip's pay is worked out from a package, or its cash line or funds change.
/// </summary>
/// <param name="BudgetId">The budget.</param>
/// <param name="PayslipId">The payslip.</param>
public sealed record PayslipPackageSetUpEvent(BudgetId BudgetId, PayslipId PayslipId) : IDomainEvent;

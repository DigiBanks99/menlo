using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a payslip in a budget gets a new name. Its net pay line is renamed with it.
/// </summary>
/// <param name="BudgetId">The ID of the budget the payslip belongs to.</param>
/// <param name="PayslipId">The ID of the payslip, which stays the same.</param>
/// <param name="Name">The payslip's new name.</param>
public sealed record PayslipRenamedEvent(BudgetId BudgetId, PayslipId PayslipId, string Name) : IDomainEvent;

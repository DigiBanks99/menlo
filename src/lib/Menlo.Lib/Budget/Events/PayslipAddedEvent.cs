using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a payslip is added to a budget.
/// </summary>
/// <param name="BudgetId">The ID of the budget the payslip belongs to.</param>
/// <param name="PayslipId">The ID of the new payslip.</param>
/// <param name="OwnerId">The member it belongs to.</param>
/// <param name="Name">The payslip's name.</param>
public sealed record PayslipAddedEvent(BudgetId BudgetId, PayslipId PayslipId, UserId OwnerId, string Name) : IDomainEvent;

using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a payslip is removed from a budget, after its net pay line is removed.
/// </summary>
/// <param name="BudgetId">The ID of the budget the payslip belonged to.</param>
/// <param name="PayslipId">The ID of the removed payslip.</param>
/// <param name="OwnerId">The member it belonged to.</param>
/// <param name="Name">The payslip's name.</param>
public sealed record PayslipRemovedEvent(BudgetId BudgetId, PayslipId PayslipId, UserId OwnerId, string Name) : IDomainEvent;

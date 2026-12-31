using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A home loan's repayment that is planned at another amount.
/// </summary>
/// <param name="Month">The first month it changes in, as its first day.</param>
/// <param name="Before">What the month's repayment was.</param>
/// <param name="After">What it is now.</param>
public sealed record HomeLoanRepaymentChange(DateOnly Month, Money Before, Money After);

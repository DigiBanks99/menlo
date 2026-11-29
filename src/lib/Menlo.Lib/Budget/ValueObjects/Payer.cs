using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A household member who pays for a budget line, and the share of it they pay. A line's payers' shares are whole
/// percentages that add to 100.
/// </summary>
/// <param name="UserId">The member, who has signed in so has a user record.</param>
/// <param name="Percent">The share they pay, from 1 to 100.</param>
public sealed record Payer(UserId UserId, int Percent);

using CSharpFunctionalExtensions;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.Errors;

namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// The increase of one member's salary in one month of the year.
/// </summary>
public sealed record MonthlyIncrease
{
    private MonthlyIncrease(UserId member, int month, decimal percent)
    {
        Member = member;
        Month = month;
        Percent = percent;
    }

    /// <summary>Gets the member.</summary>
    public UserId Member { get; }

    /// <summary>Gets the month, from 1 to 12.</summary>
    public int Month { get; }

    /// <summary>Gets the percentage: 5 is 5%. It is below 0 when the salary goes down, and never 0.</summary>
    public decimal Percent { get; }

    /// <summary>
    /// Makes an increase.
    /// </summary>
    /// <param name="member">The member. Where values are stored checks that there is one with this ID.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="percent">The percentage, from -100 to 100 with at most two decimals, and not 0.</param>
    /// <returns>The increase, or why it isn't allowed.</returns>
    public static Result<MonthlyIncrease, GlobalVariableError> Create(UserId member, int month, decimal percent)
    {
        if (month is < 1 or > 12)
        {
            return new InvalidMonthError(month);
        }

        if (percent == 0m)
        {
            return new ZeroIncreaseError();
        }

        return PercentageRule.Allows(percent, minimum: -100m)
            ? new MonthlyIncrease(member, month, percent)
            : new InvalidPercentageError(percent, minimum: -100m);
    }
}

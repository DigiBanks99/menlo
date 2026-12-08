using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// A net a suggestion was made for and the lowest figure it plans in the open months, which dismiss memory compares
/// with to see whether the net got worse.
/// </summary>
/// <param name="MemberId">The member whose net it is, or <see langword="null"/> for the household's.</param>
/// <param name="LowestPlanned">The lowest net the plan gives in an open month.</param>
public readonly record struct NetFigure(UserId? MemberId, Money LowestPlanned)
{
    /// <summary>Whether another figure is for the same net.</summary>
    /// <param name="other">The figure to compare with.</param>
    public bool IsSameNetAs(NetFigure other) => MemberId == other.MemberId;

    /// <summary>Whether this figure is lower than another for the same net.</summary>
    /// <param name="other">The figure to compare with.</param>
    public bool IsLowerThan(NetFigure other) => IsSameNetAs(other) && LowestPlanned.Amount < other.LowestPlanned.Amount;
}

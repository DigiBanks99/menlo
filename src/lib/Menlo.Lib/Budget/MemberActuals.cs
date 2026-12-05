using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// One payment split with the member who made or received its payment.
/// </summary>
/// <param name="MemberId">The member the payment is by.</param>
/// <param name="Split">The split.</param>
public sealed record MemberSplit(UserId MemberId, ActualSplit Split);

/// <summary>
/// What a budget year's payments add up to, for the household and for each member who made or received them.
/// </summary>
public sealed class MemberActuals
{
    private readonly Dictionary<UserId, Actuals> _byMember;

    private MemberActuals(Actuals household, Dictionary<UserId, Actuals> byMember)
    {
        Household = household;
        _byMember = byMember;
    }

    /// <summary>Gets nothing recorded anywhere.</summary>
    public static MemberActuals None { get; } = new(Actuals.None, []);

    /// <summary>Gets every member's payments added up together.</summary>
    public Actuals Household { get; }

    /// <summary>Gets the members who made or received a payment.</summary>
    public IReadOnlyCollection<UserId> Members => _byMember.Keys;

    /// <summary>
    /// Adds up a year's payment splits.
    /// </summary>
    /// <param name="splits">The splits of the year's payments, each with who it is by.</param>
    public static MemberActuals From(IEnumerable<MemberSplit> splits)
    {
        List<MemberSplit> all = [.. splits];
        return new MemberActuals(
            Actuals.From(all.Select(split => split.Split)),
            all.GroupBy(split => split.MemberId)
                .ToDictionary(group => group.Key, group => Actuals.From(group.Select(split => split.Split))));
    }

    /// <summary>
    /// Gets what one member's payments add up to.
    /// </summary>
    /// <param name="member">The member.</param>
    public Actuals For(UserId member) => _byMember.GetValueOrDefault(member, Actuals.None);
}

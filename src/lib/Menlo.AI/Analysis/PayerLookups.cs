using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.AI.Analysis;

/// <summary>
/// What the payers-of-a-line lookups of one run showed: for each line, the members the answer named. The proposal tool
/// reads it before it accepts a change of who pays, so a candidate can only name payers that were looked up.
/// </summary>
public sealed class PayerLookups
{
    private readonly Dictionary<LineId, HashSet<UserId>> _shown = [];

    /// <summary>
    /// Records that a lookup of a line's payers showed these members.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="members">The members the answer named: its payers now and later, and those who could take over.</param>
    public void Record(LineId line, IEnumerable<UserId> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        if (!_shown.TryGetValue(line, out HashSet<UserId>? shown))
        {
            shown = [];
            _shown[line] = shown;
        }

        shown.UnionWith(members);
    }

    /// <summary>
    /// Gets whether the line's payers were looked up in this run.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns><see langword="true"/> when a lookup of the line was answered.</returns>
    public bool WasLookedUp(LineId line) => _shown.ContainsKey(line);

    /// <summary>
    /// Gets whether a lookup of the line named the member.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="member">The member.</param>
    /// <returns><see langword="true"/> when the member was named in an answer for the line.</returns>
    public bool WasShown(LineId line, UserId member) => _shown.TryGetValue(line, out HashSet<UserId>? shown) && shown.Contains(member);
}

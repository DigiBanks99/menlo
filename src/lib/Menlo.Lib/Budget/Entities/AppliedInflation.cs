using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What another inflation did to a budget that was already made.
/// </summary>
public sealed class AppliedInflation
{
    internal AppliedInflation(int year, int linesChanged, Money difference, IReadOnlyList<CorrectedLine> lines)
    {
        Year = year;
        LinesChanged = linesChanged;
        Difference = difference;
        Lines = lines;
    }

    /// <summary>Gets the budget's year.</summary>
    public int Year { get; }

    /// <summary>Gets how many lines plan another amount in at least one month, the lines that follow a raised line included.</summary>
    public int LinesChanged { get; }

    /// <summary>Gets how much more the year plans, expenses less income. It is below zero when the year plans less.</summary>
    public Money Difference { get; }

    /// <summary>Gets the lines raised again, for next year's budget to start from.</summary>
    internal IReadOnlyList<CorrectedLine> Lines { get; }
}

/// <summary>
/// A line raised again, with what it gave next year's budget before and what it gives it now.
/// </summary>
internal sealed record CorrectedLine(LineId LineId, RaisedLine Before, RaisedLine After);

/// <summary>
/// What a line that year copy raised gives next year's budget to start from.
/// </summary>
/// <param name="January">Its raised amount in January, or <see langword="null"/> for an event line.</param>
/// <param name="December">Its December baseline to the cent, with its dated and yearly changes and no conditional ones, or
/// <see langword="null"/> for an event line.</param>
/// <param name="Events">An event line's raised amounts, by month.</param>
internal sealed record RaisedLine(Money? January, Money? December, IReadOnlyDictionary<int, Money> Events);

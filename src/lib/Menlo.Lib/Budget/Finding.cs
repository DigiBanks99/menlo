using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// A fact the rules pass found about a line, with the figures behind it. It isn't a suggestion yet: the agent turns a
/// finding into one, or into something to analyse, in a later pass. A finding can be about any line, income included,
/// because it is only a fact.
/// </summary>
/// <param name="LineId">The line the finding is about.</param>
/// <param name="LineName">The line's name, as it was when the finding was made.</param>
/// <param name="Direction">Whether the line is income or an expense.</param>
/// <param name="Trigger">What the rules noticed.</param>
/// <param name="Band">How the line is doing, which a dismissed suggestion is remembered by.</param>
/// <param name="Reason">What was noticed and the figures behind it, short enough to be a suggestion's reason.</param>
public sealed record Finding(
    LineId LineId,
    string LineName,
    LineDirection Direction,
    SuggestionTrigger Trigger,
    VarianceBand Band,
    string Reason);

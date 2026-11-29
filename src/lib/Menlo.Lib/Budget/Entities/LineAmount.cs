using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// A line's monthly amount in a commit.
/// </summary>
/// <param name="LineId">The line.</param>
/// <param name="Amount">Its amount from the commit's month onwards. Zero ends the line.</param>
public sealed record LineAmount(LineId LineId, Money Amount);

/// <summary>
/// What a commit wrote for one line.
/// </summary>
/// <param name="LineId">The line.</param>
/// <param name="Months">The planned amounts it wrote, for each month from the current month to December.</param>
public sealed record CommittedLine(LineId LineId, IReadOnlyList<PlannedAmount> Months);

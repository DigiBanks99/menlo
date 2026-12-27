using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Statements.Entities;

/// <summary>
/// One place a statement row's payment goes, as chosen or confirmed. It remembers the choice for the merchant's next row,
/// so it stays as it was when the line is removed later.
/// </summary>
public sealed class StatementRowSplit
{
    // For EF Core
    private StatementRowSplit(StatementId statementId, int position, int ordinal)
    {
        StatementId = statementId;
        Position = position;
        Ordinal = ordinal;
    }

    /// <summary>Gets the row's statement.</summary>
    public StatementId StatementId { get; }

    /// <summary>Gets the row's place on the statement.</summary>
    public int Position { get; }

    /// <summary>Gets the split's place among the row's splits, from 1.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the line, or null when the split is on a category.</summary>
    public LineId? LineId { get; private set; }

    /// <summary>Gets the category, or null when the split is on a line.</summary>
    public CategoryId? CategoryId { get; private set; }

    /// <summary>Gets how much of the payment goes there.</summary>
    public Money Amount { get; private set; }

    internal static StatementRowSplit For(StatementRow row, int ordinal, StatementRowTarget target)
    {
        StatementRowSplit split = new(row.StatementId, row.Position, ordinal);
        split.MoveTo(target);
        return split;
    }

    internal void MoveTo(StatementRowTarget target)
    {
        LineId = target.LineId;
        CategoryId = target.CategoryId;
        Amount = target.Amount;
    }
}

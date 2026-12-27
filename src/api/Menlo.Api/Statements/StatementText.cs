namespace Menlo.Api.Statements;

/// <summary>
/// A word on a page of a statement and where it sits, in points from the left.
/// </summary>
/// <param name="Text">The word.</param>
/// <param name="Left">Its left edge.</param>
/// <param name="Right">Its right edge.</param>
public sealed record StatementWord(string Text, double Left, double Right);

/// <summary>
/// The words that share a baseline on a page, from left to right.
/// </summary>
/// <param name="Words">The words. There is at least one.</param>
/// <param name="Baseline">How high the line is on the page, in points from the bottom.</param>
/// <param name="FontSize">The size of the line's text, in points.</param>
public sealed record StatementLine(IReadOnlyList<StatementWord> Words, double Baseline, double FontSize)
{
    /// <summary>The line's text, with one space between words.</summary>
    public string Text { get; } = string.Join(' ', Words.Select(word => word.Text));
}

/// <summary>
/// A page of a statement.
/// </summary>
/// <param name="Lines">Its lines, from the top down.</param>
public sealed record StatementPage(IReadOnlyList<StatementLine> Lines);

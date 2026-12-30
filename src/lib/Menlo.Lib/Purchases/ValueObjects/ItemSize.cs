using System.Text.RegularExpressions;

namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// Finds the size in the text a shop printed for an item.
/// </summary>
public static partial class ItemSize
{
    /// <summary>
    /// Finds the size in a text: a number with a unit (<c>450G</c>, <c>1.5 L</c>, <c>6PK</c>) or a count (<c>X6</c>). When there
    /// are several, the last one counts.
    /// </summary>
    /// <param name="text">The text, as it was printed.</param>
    /// <returns>The size as it was printed, or <see langword="null"/> when the text has none.</returns>
    public static string? In(string? text) =>
        text is not null && Sizes().Matches(text) is { Count: > 0 } sizes ? sizes[^1].Value : null;

    /// <summary>
    /// Takes every size out of a text.
    /// </summary>
    /// <param name="text">The text, as it was printed.</param>
    /// <returns>The rest of the text, with a space where each size was.</returns>
    public static string Without(string text) => Sizes().Replace(text, " ");

    // A size stands on its own, but in 6X330ML the 330ML does too. Nothing is taken out of a longer number, such as the
    // price in "2 X 19.90".
    [GeneratedRegex(
        """
        (?: (?<![\p{L}\p{N}.,/]) | (?<=[0-9]X) )
        (?:
            [0-9]+ (?:[.,][0-9]+)? (?: \s? (?: KG | GR? | MG | ML | CL | LTR? | L | MM | CM | M | PACK | PK ) | '? S )
            | X \s? [0-9]+
        )
        (?! [\p{L}\p{N}] | [.,][0-9] )
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Sizes();
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace Menlo.Lib.Insights;

/// <summary>
/// What a figure in a text counts.
/// </summary>
internal enum FigureKind
{
    /// <summary>A plain number, such as a count of months or a year.</summary>
    Number = 1,

    /// <summary>An amount in rand.</summary>
    Rand = 2,

    /// <summary>A percentage.</summary>
    Percent = 3
}

/// <summary>
/// A figure that a text has.
/// </summary>
/// <param name="Kind">What it counts.</param>
/// <param name="Value">How much it is.</param>
internal readonly partial record struct Figure(FigureKind Kind, decimal Value)
{
    private static readonly string[] SmallNumbers = ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    /// <summary>Every figure in a text, with digits or as a word up to ten. "One" is left out, because it is mostly not a number.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The figures with where they are. One that Menlo wouldn't write, such as "R5k" or "4,5%", has no value.</returns>
    public static IReadOnlyList<(Figure? Figure, Match Match)> In(string text) =>
    [
        .. Written.Matches(text).Select(match => (Read(match), match))
            .Concat(InWords().Matches(text).Select(match =>
                ((Figure?)new Figure(FigureKind.Number, Array.IndexOf(SmallNumbers, match.Value.ToLowerInvariant()) + 2), match)))
            .OrderBy(found => found.match.Index)
    ];

    /// <summary>A figure in digits: "R 1 234", "4.5%" or "2028".</summary>
    [GeneratedRegex(
        """
        (?<minus>(?<![^\s(])[-\u2212\u2013])?
        (?<rand>\bR[ \u00a0\u202f]?)?
        (?<minus>[-\u2212\u2013])?
        (?<number>(?:[0-9]{1,3}(?:[ \u00a0\u202f][0-9]{3})+(?![0-9])|[0-9]+)(?:\.[0-9]+)?)
        (?<glued>(?:,[0-9]+)+)?
        (?<percent>\s?%|\s?per\s?cent\b)?
        (?<glued>\p{L}+)?
        """,
        RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    public static partial Regex Written { get; }

    [GeneratedRegex(@"\b(?:two|three|four|five|six|seven|eight|nine|ten)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InWords();

    private static Figure? Read(Match match)
    {
        bool isRand = match.Groups["rand"].Success;
        bool isPercent = match.Groups["percent"].Success;
        string digits = string.Concat(match.Groups["number"].Value.Where(character => character is '.' or (>= '0' and <= '9')));
        if (match.Groups["glued"].Success || (isRand && isPercent) || !decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value))
        {
            return null;
        }

        return new Figure(
            isRand ? FigureKind.Rand : isPercent ? FigureKind.Percent : FigureKind.Number,
            match.Groups["minus"].Success ? -value : value);
    }
}

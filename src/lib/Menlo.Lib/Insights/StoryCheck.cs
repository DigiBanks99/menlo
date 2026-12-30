using System.Globalization;
using System.Text.RegularExpressions;

namespace Menlo.Lib.Insights;

/// <summary>
/// Why a text of the model isn't shown.
/// </summary>
public enum StoryRefusalReason
{
    /// <summary>It isn't in the form that was asked for.</summary>
    Unreadable = 1,

    /// <summary>A part is empty.</summary>
    Empty = 2,

    /// <summary>A part is longer than its limit, or there are too many of them.</summary>
    TooLong = 3,

    /// <summary>It tells the household what to do.</summary>
    TellsWhatToDo = 4,

    /// <summary>It has a figure that isn't in the facts.</summary>
    Figure = 5,

    /// <summary>It has a name that isn't in the facts.</summary>
    Name = 6,

    /// <summary>It says that something went up or down when the facts say the opposite.</summary>
    Direction = 7,

    /// <summary>It doesn't connect facts of different stories.</summary>
    Connection = 8
}

/// <summary>
/// A text that isn't shown.
/// </summary>
/// <param name="Reason">Why.</param>
/// <param name="Explanation">The same in a sentence for the model. It can quote the text, so it is never logged.</param>
public sealed record StoryRefusal(StoryRefusalReason Reason, string Explanation);

/// <summary>
/// Decides whether a text of the model may be shown. It must say nothing that the facts don't: a simple sentence is
/// better than a wrong one.
/// </summary>
public static partial class StoryCheck
{
    /// <summary>How long a title may be.</summary>
    public const int TitleLength = 80;

    /// <summary>How long the sentence may be.</summary>
    public const int SentenceLength = 200;

    /// <summary>How long what it means may be.</summary>
    public const int MeaningLength = 400;

    /// <summary>How long a possible cause and a thing to consider may be.</summary>
    public const int ItemLength = 120;

    /// <summary>How many possible causes and how many things to consider there may be.</summary>
    public const int Items = 3;

    // Stands for a name of the facts, so that nothing in it is read as a figure or as another name
    private const string AName = "it";

    private static readonly HashSet<string> KnownWords = [.. CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Where(month => month.Length > 0), "Menlo"];

    /// <summary>
    /// Checks a text against the facts it was written from.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="facts">The facts.</param>
    /// <returns>Why it is refused, or <see langword="null"/> when it may be shown.</returns>
    public static StoryRefusal? Check(WrittenText text, StoryFacts facts)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(facts);

        if (CheckLengths(text) is { } wrongLength)
        {
            return wrongLength;
        }

        Regex? names = NamesIn(facts);
        string[] told = [.. new[] { text.Title, text.Sentence, text.Meaning }.Select(Plain)];
        string[] causes = [.. text.PossibleCauses.Select(Plain)];
        string[] all = [.. told, .. causes, .. text.Options.Select(Plain)];

        string[] plainFacts = [.. facts.Facts.Select(Plain)];
        bool somethingRose = facts.Moves.Any(move => move.IsUp) || plainFacts.Any(Rises().IsMatch);
        bool somethingFell = facts.Moves.Any(move => !move.IsUp) || plainFacts.Any(Falls().IsMatch);

        return First(all, CheckTone)
            ?? CheckFigures(all, plainFacts)
            ?? CheckNames(all, facts.Names)
            ?? First([.. told, .. causes], part => CheckMoves(part, facts.Moves))
            ?? First(told, part => CheckWayOfAll(part, somethingRose, somethingFell));

        string Plain(string part) => names?.Replace(part, AName) ?? part;
    }

    private static StoryRefusal? First(IEnumerable<string> parts, Func<string, StoryRefusal?> check) =>
        parts.Select(check).FirstOrDefault(refusal => refusal is not null);

    private static StoryRefusal? CheckLengths(WrittenText text)
    {
        (string Name, string Text, int Limit)[] parts =
        [
            ("title", text.Title, TitleLength),
            ("sentence", text.Sentence, SentenceLength),
            ("meaning", text.Meaning, MeaningLength),
            .. text.PossibleCauses.Select(cause => ("possible cause", cause, ItemLength)),
            .. text.Options.Select(option => ("thing to consider", option, ItemLength))
        ];

        if (parts.FirstOrDefault(part => string.IsNullOrWhiteSpace(part.Text)) is { Name: not null } empty)
        {
            return new StoryRefusal(StoryRefusalReason.Empty, $"The {empty.Name} is empty.");
        }

        if (parts.FirstOrDefault(part => part.Text.Length > part.Limit) is { Name: not null } tooLong)
        {
            return new StoryRefusal(StoryRefusalReason.TooLong, $"The {tooLong.Name} is longer than {Text(tooLong.Limit)} characters: \"{tooLong.Text}\".");
        }

        return text.PossibleCauses.Count > Items || text.Options.Count > Items
            ? new StoryRefusal(StoryRefusalReason.TooLong, $"There may be at most {Text(Items)} possible causes and {Text(Items)} things to consider.")
            : null;
    }

    private static StoryRefusal? CheckTone(string part) => Orders().Match(part) is { Success: true } order
        ? new StoryRefusal(StoryRefusalReason.TellsWhatToDo, $"It tells the household what to do: \"{order.Value}\".")
        : null;

    private static StoryRefusal? CheckFigures(IReadOnlyList<string> parts, IReadOnlyList<string> facts)
    {
        HashSet<Figure?> known = [.. facts.SelectMany(Figure.In).Select(found => found.Figure)];

        foreach (string part in parts)
        {
            if (NumberWords().Match(part) is { Success: true } word)
            {
                return new StoryRefusal(StoryRefusalReason.Figure, $"\"{word.Value}\" is a number in words. Write only figures of the facts, in digits.");
            }

            if (Figure.In(part).FirstOrDefault(found => found.Figure is null || !known.Contains(found.Figure)) is { Match: { } wrong })
            {
                return new StoryRefusal(StoryRefusalReason.Figure, $"\"{wrong.Value.Trim()}\" isn't a figure of the facts.");
            }

            // Such as a half as one character, or digits of another alphabet
            if (part.FirstOrDefault(character => char.IsNumber(character) && !char.IsAsciiDigit(character)) is var other and not '\0')
            {
                return new StoryRefusal(StoryRefusalReason.Figure, $"\"{other}\" isn't a figure of the facts.");
            }
        }

        return null;
    }

    private static StoryRefusal? CheckNames(IReadOnlyList<string> parts, IReadOnlyList<string> names)
    {
        // A part of a name is enough to know it by
        HashSet<string> known = new(names.SelectMany(name => Words().Matches(name)).Select(word => word.Value), StringComparer.OrdinalIgnoreCase);

        foreach (string part in parts)
        {
            // An amount's R is no name
            string words = Figure.Written.Replace(part, match => new string(' ', match.Length));
            Match? unknown = Words().Matches(words).FirstOrDefault(word =>
                !known.Contains(word.Value)
                && !KnownWords.Contains(word.Value)
                && (word.Value.Any(IsForeign) || (word.Value.Any(char.IsUpper) && !StartsASentence(words, word.Index))));

            if (unknown is not null)
            {
                return new StoryRefusal(StoryRefusalReason.Name, $"\"{unknown.Value}\" isn't a name of the facts, and only names have a capital letter within a sentence.");
            }
        }

        return null;
    }

    // Letters that aren't Latin have no capitals to know a name by
    private static bool IsForeign(char letter) => letter > '\u024f' && char.IsLetter(letter);

    private static bool StartsASentence(string text, int index)
    {
        string before = text[..index].TrimEnd(' ', '\u00a0', '\t', '\r', '\n', '"', '\'', '(', '\u201c', '\u2018');
        return before.Length == 0 || (before[^1] is '.' or '!' or '?' && !Abbreviations().IsMatch(before));
    }

    private static StoryRefusal? CheckMoves(string part, IReadOnlyList<FigureMove> moves)
    {
        List<(Figure Figure, Figure? From, bool IsUp)> known =
        [
            .. moves.Select(move => (ReadOne(move.Figure), move.From is { } from ? ReadOne(from) : (Figure?)null, move.IsUp))
        ];

        foreach (string clause in Clauses().Split(part))
        {
            bool saysUp = UpWords().IsMatch(clause);
            bool saysDown = DownWords().IsMatch(clause);
            if (saysUp == saysDown)
            {
                continue;
            }

            foreach ((Figure? figure, Match match) in Figure.In(clause))
            {
                List<bool> ways = [.. known.Where(move => move.Figure == figure).Select(move => move.IsUp).Distinct()];
                if (ways is [var isUp] && isUp != saysUp)
                {
                    return new StoryRefusal(StoryRefusalReason.Direction, $"The facts say that \"{match.Value.Trim()}\" is {(isUp ? "up or more" : "down or less")}, not the opposite.");
                }
            }
        }

        // "From" what it came to, "to" what it came from
        IReadOnlyList<(Figure? Figure, Match Match)> figures = Figure.In(part);
        foreach (((Figure? first, Match start), (Figure? second, Match end)) in figures.Zip(figures.Skip(1)))
        {
            bool isFromTo = From().IsMatch(part[..start.Index]) && To().IsMatch(part[(start.Index + start.Length)..end.Index]);
            if (isFromTo
                && known.Any(move => move.Figure == first && move.From == second)
                && !known.Any(move => move.Figure == second && move.From == first))
            {
                return new StoryRefusal(StoryRefusalReason.Direction, $"The facts say that it went from \"{end.Value.Trim()}\" to \"{start.Value.Trim()}\", not the opposite.");
            }
        }

        return null;
    }

    // Without a figure beside it, a rise or a fall is only right when something in the facts went that way
    private static StoryRefusal? CheckWayOfAll(string part, bool somethingRose, bool somethingFell)
    {
        Match rise = Rises().Match(part);
        if (rise.Success && !somethingRose)
        {
            return new StoryRefusal(StoryRefusalReason.Direction, $"It says \"{rise.Value}\", but nothing in the facts went up.");
        }

        Match fall = Falls().Match(part);
        return fall.Success && !somethingFell
            ? new StoryRefusal(StoryRefusalReason.Direction, $"It says \"{fall.Value}\", but nothing in the facts went down.")
            : null;
    }

    private static Figure ReadOne(string figure) => Figure.In(figure) is [({ } read, _)]
        ? read
        : throw new ArgumentException("A move has one figure.", nameof(figure));

    private static Regex? NamesIn(StoryFacts facts)
    {
        List<string> names = [.. facts.Names.Where(name => name.Length > 1).OrderByDescending(name => name.Length).Select(name => string.Join(@"\s+", name.Split(' ').Select(Regex.Escape)))];
        return names.Count == 0
            ? null
            : new Regex($@"(?<![\p{{L}}\p{{N}}])(?:{string.Join('|', names)})(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"\byou\s+(?:(?:\p{L}+ly|also|still|now)\s+)?(?:must|should|need\s+to)\b", Loose)]
    private static partial Regex Orders();

    [GeneratedRegex(
        @"\b(?:eleven|twelve|(?:thir|four|fif|six|seven|eigh|nine)teen|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety|dozens?|hundreds?|thousands?|millions?|billions?"
        + @"|twice|half|halves|halved|thirds|quarters|fifths|(?:a|one)\s+(?:third|quarter|fifth|tenth)|doubl(?:e[ds]?|ing)|tripl(?:e[ds]?|ing)|(?:two|three|four|five|ten)fold)\b",
        Loose)]
    private static partial Regex NumberWords();

    [GeneratedRegex(@"\p{L}[\p{L}\p{M}]*", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    [GeneratedRegex(@"\b(?:e\.g|i\.e|vs|incl|approx)\.$", Loose)]
    private static partial Regex Abbreviations();

    [GeneratedRegex(@"[.;:!?,]\s+|\s+(?:and|but|while|whereas|although)\s+", Loose)]
    private static partial Regex Clauses();

    [GeneratedRegex(@"\b(?:up(?!\s+to\b)|higher|more|extra|above|exceed\w*|over\s+(?:by|plan|budget|(?:the|your|its|their)\s+(?:plan|budget)))\b|" + RiseWords, Loose)]
    private static partial Regex UpWords();

    [GeneratedRegex(@"\b(?:down|lower|less|fewer|below|cheaper|sav(?:e[ds]?|ing)|under\s+(?:by|plan|budget|(?:the|your|its|their)\s+(?:plan|budget)))\b|" + FallWords, Loose)]
    private static partial Regex DownWords();

    [GeneratedRegex(RiseWords, Loose)]
    private static partial Regex Rises();

    [GeneratedRegex(FallWords, Loose)]
    private static partial Regex Falls();

    [GeneratedRegex(@"\bfrom\s+(?:about\s+)?$", Loose)]
    private static partial Regex From();

    [GeneratedRegex(@"^[^.;!?]*\bto\s+(?:about\s+)?$", Loose)]
    private static partial Regex To();

    private const string RiseWords = @"\b(?:(?:go|goes|going|gone|went)\s+up|rose|rise[sn]?|rising|increas(?:e[ds]?|ing)|climb(?:s|ed|ing)?|jump(?:s|ed|ing)?|gr[eo]w(?:s|n|ing)?)\b";

    private const string FallWords = @"\b(?:(?:go|goes|going|gone|went)\s+down|fell|fall(?:s|en|ing)?|drop(?:s|ped|ping)?|decreas(?:e[ds]?|ing)|declin(?:e[ds]?|ing)|shr[aiu]nk(?:s|ing)?|lowered)\b";
}

using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Menlo.Api.Statements;

/// <summary>
/// Reads a statement's table of transactions by where the words sit on the page. The headings give the layout and the
/// columns, and an amount belongs to the column its right edge is nearest to. Every line of the table becomes a row or
/// an unread row; only headings, page numbers, the balances and totals the layout names, and a
/// credit card's card numbers and foreign amounts are left out.
/// </summary>
/// <param name="Layout">The kind of account.</param>
/// <param name="Rows">The rows, in statement order.</param>
internal sealed partial record StatementTable(StatementLayout Layout, IReadOnlyList<ReadStatementRow> Rows)
{
    // Digits this far apart or less, as a share of the text size, are one number: a space between thousands is narrower
    // than the gap between two columns
    private const double ThousandsGapShare = 0.6;

    // Lines no further apart than this many times the text size are one block, however far apart the rows are
    private const double BlockGapShare = 2.2;

    // Headings stacked over each other take up at most this many times the text size
    private const double HeadingHeightShare = 4;

    // Rows may sit this much further apart than usual and still be one table
    private const double PitchSlack = 1.3;

    private static readonly HashSet<string> HeadingWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "transaction", "transactions", "posting", "purchase", "date", "description", "details", "amount", "balance",
        "accrued", "bank", "charge", "charges", "fees", "in", "rand", "r", "zar",
        "tran", "straight", "budget", "facility"
    };

    [GeneratedRegex(@"^(?<whole>\d{1,3}(?:,\d{3})+|\d+)\.(?<cents>\d{2})(?<mark>cr|dr)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex(@"^(?:opening|closing)\s+balance\b|^balance\s+(?:brought|carried)\s+forward\b|^turnover\b|^(?:sub\s*-?\s*)?totals?\b|^page\s+\d+\b|^card\s+(?:no|number|total)\b|^foreign\s+amount\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Furniture();

    [GeneratedRegex(@"^closing\s+balance\b|^turnover\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TableEnd();

    // A card number with some of its digits hidden, in one piece or in groups of four
    [GeneratedRegex(@"(?<!\S)(?:\d{4}[ -])*\d{0,8}(?:\*+|[xX]{2,})(?:[ -]?[\d*xX]{4})*[\d*xX]{0,3}(?<=\d{3})(?!\S)", RegexOptions.CultureInvariant)]
    private static partial Regex MaskedCardNumber();

    /// <summary>
    /// Reads the table, or returns null when no page has the headings of a layout Menlo knows.
    /// </summary>
    public static StatementTable? Read(IReadOnlyList<StatementPage> pages)
    {
        List<ReadStatementRow> rows = [];
        Columns? columns = null;
        StatementLayout? layout = null;

        foreach (StatementPage page in pages)
        {
            int start = 0;
            Heading? heading = FindHeading(page.Lines, 0);
            while (true)
            {
                if (columns is not null)
                {
                    rows.AddRange(ReadBlock(page.Lines, start, heading?.FirstLine ?? page.Lines.Count, afterHeading: start > 0, columns));
                }

                if (heading is null)
                {
                    break;
                }

                columns = heading.Columns;
                layout ??= columns.Layout;
                start = heading.LastLine + 1;
                heading = FindHeading(page.Lines, start);
            }
        }

        return layout is { } known ? new StatementTable(known, rows) : null;
    }

    // A cheque account's headings are on one line. A credit card's are stacked, such as Tran over Date, so they are
    // looked for in the fewest lines above each line that hold them all
    private static Heading? FindHeading(IReadOnlyList<StatementLine> lines, int from)
    {
        for (int last = from; last < lines.Count; last++)
        {
            if (Columns.OfChequeAccount(lines[last].Words) is { } cheque)
            {
                return new Heading(last, last, cheque);
            }

            for (int first = last; first >= from && lines[first].Baseline - lines[last].Baseline <= HeadingHeightShare * lines[last].FontSize; first--)
            {
                if (Columns.OfCreditCard([.. lines.Skip(first).Take(last - first + 1).SelectMany(line => line.Words)]) is { } card)
                {
                    return new Heading(first, last, card);
                }
            }
        }

        return null;
    }

    // The table runs from its heading, or its first dated line on a page that doesn't repeat the heading, to its last
    // dated line. Lines that sit right against it are part of it: they are rows gone wrong
    private static IEnumerable<ReadStatementRow> ReadBlock(
        IReadOnlyList<StatementLine> lines,
        int start,
        int end,
        bool afterHeading,
        Columns columns)
    {
        int tableEnd = Enumerable.Range(start, end - start).FirstOrDefault(index => TableEnd().IsMatch(lines[index].Text), end);
        int[] dated = [.. Enumerable.Range(start, tableEnd - start).Where(index => StartsWithDay(lines[index]))];
        double pitch = Pitch(lines, dated);

        int first = afterHeading || dated.Length == 0 ? start : dated[0];
        while (first > start && AreAdjacent(first - 1))
        {
            first--;
        }

        // With no dated line, only what sits right under a heading can be the table
        int last = dated.Length > 0 ? dated[^1] : start - 1;
        while (last + 1 < tableEnd && (afterHeading || dated.Length > 0) && AreAdjacent(last))
        {
            last++;
        }

        for (int index = first; index < end; index++)
        {
            StatementLine line = lines[index];

            // After its closing balance the table is done, but a dated line with an amount is never dropped in silence
            bool belongs = index <= last || (StartsWithDay(line) && EndsWithNumber(line));
            if (belongs && !IsFurniture(line))
            {
                yield return ReadRow(line, columns);
            }
        }

        bool AreAdjacent(int above) =>
            lines[above].Baseline - lines[above + 1].Baseline <= Math.Max(pitch, BlockGapShare * lines[above + 1].FontSize);
    }

    // How far apart the table's rows usually are, with some room to spare. Zero when there are too few to tell
    private static double Pitch(IReadOnlyList<StatementLine> lines, int[] dated)
    {
        double[] gaps = [.. dated.Zip(dated.Skip(1), (above, below) => lines[above].Baseline - lines[below].Baseline).Order()];
        return gaps.Length == 0 ? 0 : PitchSlack * gaps[gaps.Length / 2];
    }

    private static bool StartsWithDay(StatementLine line) => TakeDay(line.Words, 0, line.Words.Count) is not null;

    private static bool EndsWithNumber(StatementLine line) => TakeNumber(line, line.Words.Count - 1) is not null;

    private static bool IsFurniture(StatementLine line)
    {
        // A balance brought forward may carry a date
        int from = TakeDay(line.Words, 0, line.Words.Count)?.Length ?? 0;
        string text = string.Join(' ', line.Words.Skip(from).Select(word => word.Text));

        return from == 0
            ? Furniture().IsMatch(text) || line.Words.All(word => HeadingWords.Contains(word.Text.Trim('(', ')', ':', '*')))
            : DatedBalance().IsMatch(text);
    }

    // On a dated line only a balance is left out, so a shop called Total stays a row
    [GeneratedRegex(@"^(?:(?:opening|closing)\s+balance|balance\s+(?:brought|carried)\s+forward)\s*[\d ,.]*(?:cr|dr)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DatedBalance();

    private static ReadStatementRow ReadRow(StatementLine line, Columns columns)
    {
        IReadOnlyList<StatementWord> words = line.Words;
        if (TakeDay(words, 0, words.Count) is not { } posted)
        {
            return Unread(line);
        }

        // The numbers at the end of the line, from right to left
        List<Figure> figures = [];
        for (int at = words.Count - 1; at >= posted.Length && TakeNumber(line, at) is { } figure; at = figure.FirstWord - 1)
        {
            figures.Add(figure);
        }

        figures.Reverse();

        if (FindAmount(figures, columns) is not { } found)
        {
            return Unread(line);
        }

        (Figure amount, Figure? balance) = found;
        (MonthAndDay day, string description) = Describe(words, posted, amount);

        Money rand = Money.Create(amount.Value, "ZAR").Value;
        if (rand.Amount <= 0 || !Money.IsStorable(amount.Value) || (balance is not null && !Money.IsStorable(balance.Value)))
        {
            return Unread(line);
        }

        // Without a mark a balance is overdrawn, as an amount without one is money out
        return new ReadStatementRow.Read(
            day,
            description,
            rand,
            amount.Mark == Mark.Credit ? StatementDirection.MoneyIn : StatementDirection.MoneyOut,
            balance is null ? null : Money.Create(balance.Mark == Mark.Credit ? balance.Value : -balance.Value, "ZAR").Value);
    }

    // On a cheque account the amount is the figure before the balance, and a figure after the balance is a charge that
    // gets its own row later. On a credit card the amount is the last figure, under Straight
    // Facility. One under Budget Facility isn't a plain purchase
    private static (Figure Amount, Figure? Balance)? FindAmount(List<Figure> figures, Columns columns)
    {
        if (columns.Layout == StatementLayout.CreditCard)
        {
            return figures is [.., { Mark: not Mark.Debit } last] && columns.IsFirstNearest(last.Right) ? (last, null) : null;
        }

        int balance = figures.FindIndex(figure => columns.IsSecondNearest(figure.Right));
        return balance > 0 ? (figures[balance - 1], figures[balance]) : null;
    }

    // The words between the day and the amount: the description, and perhaps the card number and day of the purchase
    private static (MonthAndDay Day, string Description) Describe(IReadOnlyList<StatementWord> words, Taken posted, Figure amount)
    {
        MonthAndDay day = posted.Day;
        int from = posted.Length;
        if (TakeDay(words, from, amount.FirstWord) is { } purchased)
        {
            day = purchased.Day;
            from += purchased.Length;
        }

        string text = string.Join(' ', words.Skip(from).Take(amount.FirstWord - from).Select(word => word.Text));
        Match card = MaskedCardNumber().Match(text);
        if (card.Success && StatementDates.ParseDay(text[(card.Index + card.Length)..].Trim()) is { } bought)
        {
            day = bought;
            text = text[..card.Index];
        }

        return (day, WithoutCardNumbers(text));
    }

    private static ReadStatementRow.Unread Unread(StatementLine line) => new(WithoutCardNumbers(line.Text));

    private static string WithoutCardNumbers(string text) =>
        string.Join(' ', MaskedCardNumber().Replace(text, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    // The day and month may be one word or two
    private static Taken? TakeDay(IReadOnlyList<StatementWord> words, int from, int end)
    {
        if (from < end && StatementDates.ParseDay(words[from].Text) is { } one)
        {
            return new Taken(one, 1);
        }

        return from + 1 < end && StatementDates.ParseDay($"{words[from].Text} {words[from + 1].Text}") is { } two
            ? new Taken(two, 2)
            : null;
    }

    // Reads the number that ends at a word: its Cr or Dr may stand apart, and so may its thousands
    private static Figure? TakeNumber(StatementLine line, int lastWord)
    {
        IReadOnlyList<StatementWord> words = line.Words;
        int at = lastWord;
        Mark mark = MarkOf(words[at].Text);
        if (mark != Mark.None)
        {
            at--;
        }

        if (at < 0 || Number().Match(words[at].Text) is not { Success: true } number || (mark != Mark.None && number.Groups["mark"].Success))
        {
            return null;
        }

        if (mark == Mark.None)
        {
            mark = MarkOf(number.Groups["mark"].Value);
        }

        string whole = number.Groups["whole"].Value;
        while (at > 0
            && whole.Split(',')[0].Length == 3
            && words[at - 1].Text is { Length: <= 3 } thousands
            && thousands.All(char.IsAsciiDigit)
            && words[at].Left - words[at - 1].Right <= ThousandsGapShare * line.FontSize)
        {
            whole = $"{thousands},{whole}";
            at--;
        }

        return decimal.TryParse(
            $"{whole.Replace(",", string.Empty, StringComparison.Ordinal)}.{number.Groups["cents"].Value}",
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out decimal value)
            ? new Figure(value, mark, at, words[lastWord].Right)
            : null;
    }

    private static Mark MarkOf(string text) => text.ToUpperInvariant() switch
    {
        "CR" => Mark.Credit,
        "DR" => Mark.Debit,
        _ => Mark.None
    };

    private enum Mark
    {
        None,
        Credit,
        Debit
    }

    private sealed record Figure(decimal Value, Mark Mark, int FirstWord, double Right);

    private sealed record Taken(MonthAndDay Day, int Length);

    private sealed record Heading(int FirstLine, int LastLine, Columns Columns);

    // The right edges of the headings over the figures: Amount, Balance and perhaps charges on a cheque account,
    // Straight Facility and Budget Facility on a credit card
    private sealed record Columns(StatementLayout Layout, double First, double Second, double? Third)
    {
        public static Columns? OfChequeAccount(IReadOnlyList<StatementWord> words) =>
            Find(words, "date") is not null
            && (Find(words, "description") ?? Find(words, "details") ?? Find(words, "transaction")) is not null
            && Find(words, "amount") is { } amount
            && Find(words, "balance") is { } balance
            && balance.Left >= amount.Right
                ? new Columns(StatementLayout.ChequeAccount, amount.Right, balance.Right, words[^1] == balance ? null : words[^1].Right)
                : null;

        public static Columns? OfCreditCard(IReadOnlyList<StatementWord> words) =>
            Find(words, "date") is not null
            && Find(words, "details") is not null
            && Find(words, "straight") is { } straight
            && Find(words, "budget") is { } budget
            && Find(words, "facility") is not null
            && budget.Left >= straight.Right
                ? new Columns(StatementLayout.CreditCard, WithFacility(words, straight), WithFacility(words, budget), null)
                : null;

        /// <summary>Whether a figure with this right edge is in the first column.</summary>
        public bool IsFirstNearest(double right) => Math.Abs(right - First) < Math.Abs(right - Second);

        /// <summary>Whether a figure with this right edge is in the second column.</summary>
        public bool IsSecondNearest(double right)
        {
            double distance = Math.Abs(right - Second);
            return distance <= Math.Abs(right - First) && (Third is not { } third || distance <= Math.Abs(right - third));
        }

        // Facility sits under Straight and under Budget, and may reach further right
        private static double WithFacility(IReadOnlyList<StatementWord> words, StatementWord over) => words
            .Where(word => Is(word, "facility") && word.Left < over.Right && word.Right > over.Left)
            .Select(word => word.Right)
            .Append(over.Right)
            .Max();

        private static StatementWord? Find(IReadOnlyList<StatementWord> words, string heading) =>
            words.FirstOrDefault(word => Is(word, heading));

        private static bool Is(StatementWord word, string heading) =>
            word.Text.Trim('(', ')', ':', '*').Equals(heading, StringComparison.OrdinalIgnoreCase);
    }
}

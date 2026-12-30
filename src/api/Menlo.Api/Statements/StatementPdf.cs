using CSharpFunctionalExtensions;
using Menlo.Lib.Statements.Errors;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Exceptions;

namespace Menlo.Api.Statements;

/// <summary>
/// Opens a statement's PDF and takes the words off its pages, with their positions. The PDF stays in memory.
/// </summary>
public static class StatementPdf
{
    // A PDF starts with this, though a few bytes may come first
    private const int HeaderSearchLength = 1024;

    // Words whose baselines differ by less than this share of the text size are on one line
    private const double SameLineShare = 0.35;

    /// <summary>
    /// Opens the PDF with the first password that fits, and reads its pages.
    /// </summary>
    /// <param name="pdf">The file.</param>
    /// <param name="passwords">The passwords to try, in order.</param>
    public static Result<IReadOnlyList<StatementPage>, StatementError> Read(byte[] pdf, IReadOnlyList<string> passwords)
    {
        if (pdf.AsSpan(0, Math.Min(pdf.Length, HeaderSearchLength)).IndexOf("%PDF-"u8) < 0)
        {
            return new NotAPdfError();
        }

        // Only PdfPig's work is inside: a mistake in how Menlo reads the words isn't a damaged file
        List<List<Word>> pages;
        try
        {
            using PdfDocument document = PdfDocument.Open(pdf, new ParsingOptions { Passwords = [.. passwords] });

            pages = [.. document.GetPages().Select(page => page.GetWords().ToList())];
        }
        catch (PdfDocumentEncryptedException)
        {
            return passwords.Count == 0 ? new NoStatementPasswordError() : new WrongStatementPasswordError();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A damaged PDF makes PdfPig throw many kinds of exception, and each means the same here.
            // Not logged: the message could quote the file.
            return new NotAPdfError();
        }

        return pages.Select(ReadPage).ToList();
    }

    private static StatementPage ReadPage(List<Word> words)
    {
        List<StatementLine> lines = [];
        List<Word> line = [];

        foreach (Word word in words
            .Where(word => word.TextOrientation == TextOrientation.Horizontal && !string.IsNullOrWhiteSpace(word.Text))
            .OrderByDescending(Baseline))
        {
            if (line.Count > 0 && Baseline(line[0]) - Baseline(word) > SameLineShare * Math.Max(FontSize(line[0]), FontSize(word)))
            {
                lines.Add(ToLine(line));
                line = [];
            }

            line.Add(word);
        }

        if (line.Count > 0)
        {
            lines.Add(ToLine(line));
        }

        return new StatementPage(lines);
    }

    private static StatementLine ToLine(List<Word> words) => new(
        [
            .. words
                .OrderBy(word => word.BoundingBox.Left)
                .Select(word => new StatementWord(word.Text.Trim(), word.BoundingBox.Left, word.BoundingBox.Right))
        ],
        Baseline(words[0]),
        words.Max(FontSize));

    private static double Baseline(Word word) => word.Letters[0].StartBaseLine.Y;

    private static double FontSize(Word word) => Math.Max(word.Letters[0].PointSize, 1);
}

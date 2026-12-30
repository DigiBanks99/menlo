using CSharpFunctionalExtensions;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.Extensions.Options;

namespace Menlo.Api.Statements;

/// <summary>
/// What was read from a statement's PDF.
/// </summary>
/// <param name="Layout">The kind of account.</param>
/// <param name="Period">The days it covers, or null when they couldn't be found.</param>
/// <param name="Rows">Its rows, in statement order.</param>
public sealed record StatementReading(StatementLayout Layout, StatementPeriod? Period, IReadOnlyList<ReadStatementRow> Rows);

/// <summary>
/// Reads an FNB cheque account or credit card statement from its PDF. It works in memory. Only an error of
/// PdfPig is logged, in full, and it can quote the statement.
/// </summary>
public sealed class StatementReader(IOptions<StatementOptions> options, ILogger<StatementReader> logger)
{
    /// <summary>
    /// Reads a statement.
    /// </summary>
    /// <param name="pdf">The PDF, locked or not.</param>
    /// <returns>What was read, or why the file is refused.</returns>
    public Result<StatementReading, StatementError> Read(byte[] pdf)
    {
        string[] passwords = [.. options.Value.Passwords.Where(password => !string.IsNullOrWhiteSpace(password))];

        return StatementPdf.Read(pdf, passwords, logger).Bind(Read);
    }

    private static Result<StatementReading, StatementError> Read(IReadOnlyList<StatementPage> pages)
    {
        if (StatementTable.Read(pages) is not { } table)
        {
            return new UnknownStatementLayoutError();
        }

        return new StatementReading(table.Layout, StatementPeriodFinder.Find(pages), table.Rows);
    }
}

using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Statements.Errors;

/// <summary>
/// Base class for statement domain errors.
/// </summary>
/// <param name="code">Machine-readable error code.</param>
/// <param name="message">Human-readable error message.</param>
public class StatementError(string code, string message) : Error(code, message);

/// <summary>Error indicating no file was sent.</summary>
public sealed class StatementFileMissingError()
    : StatementError("Statement.FileMissing", "Choose the statement's PDF.");

/// <summary>Error indicating the file sent isn't a PDF that can be read.</summary>
public sealed class NotAPdfError()
    : StatementError("Statement.NotAPdf", "That file isn't a PDF Menlo can open.");

/// <summary>Error indicating the file sent is larger than a statement may be.</summary>
/// <param name="maxMegabytes">The largest size allowed, in megabytes.</param>
public sealed class StatementTooLargeError(int maxMegabytes)
    : StatementError("Statement.TooLarge", $"That file is larger than {maxMegabytes} MB.");

/// <summary>Error indicating the PDF is locked and Menlo has no password to try.</summary>
public sealed class NoStatementPasswordError()
    : StatementError("Statement.NoPassword", "That PDF is locked, and no statement password is set up in Menlo.");

/// <summary>Error indicating none of the configured passwords opens the PDF.</summary>
public sealed class WrongStatementPasswordError()
    : StatementError("Statement.WrongPassword", "None of the statement passwords set up in Menlo opens that PDF.");

/// <summary>Error indicating the PDF isn't laid out as a statement Menlo knows.</summary>
public sealed class UnknownStatementLayoutError()
    : StatementError("Statement.UnknownLayout", "That PDF doesn't look like an FNB cheque account or credit card statement.");

/// <summary>Error indicating a statement has no rows at all.</summary>
public sealed class NoStatementRowsError()
    : StatementError("Statement.NoRows", "Menlo found no rows on that statement.");

/// <summary>Error indicating the member a statement was uploaded for isn't one of the household.</summary>
public sealed class UnknownStatementMemberError()
    : StatementError("Statement.UnknownMember", "Choose whose statement it is.");

/// <summary>Error indicating a statement isn't there, or was discarded.</summary>
public sealed class StatementNotFoundError()
    : StatementError("Statement.NotFound", "That statement is already gone.");

/// <summary>Error indicating a period ends before it starts.</summary>
public sealed class StatementPeriodBackwardsError()
    : StatementError("Statement.PeriodBackwards", "The last day can't be before the first day.");

/// <summary>Error indicating a period is too long for a day and month to mean one date.</summary>
public sealed class StatementPeriodTooLongError()
    : StatementError("Statement.PeriodTooLong", "A statement can't cover more than a year.");

/// <summary>Error indicating the days a statement covers are already known.</summary>
public sealed class StatementPeriodKnownError()
    : StatementError("Statement.PeriodKnown", "Menlo already has the days this statement covers.");

/// <summary>Error indicating a row's day doesn't exist near the period, such as 29 February.</summary>
/// <param name="day">The row's day.</param>
public sealed class StatementPeriodMissesDayError(MonthAndDay day)
    : StatementError("Statement.PeriodMissesDay", "The statement has a row on 29 February, which those days don't fit.")
{
    /// <summary>Gets the day that doesn't exist near the period.</summary>
    public MonthAndDay Day { get; } = day;
}

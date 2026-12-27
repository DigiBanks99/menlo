using CSharpFunctionalExtensions;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using System.Text.RegularExpressions;

namespace Menlo.Api.Statements;

/// <summary>
/// Finds the first and last day a statement says it covers.
/// </summary>
internal static class StatementPeriodFinder
{
    /// <summary>
    /// Finds the period: a range of dates on a line that says "period" or, when no line does, the only range on the
    /// statement. With two different ranges to choose from it finds none, rather than guess.
    /// </summary>
    public static StatementPeriod? Find(IReadOnlyList<StatementPage> pages)
    {
        List<(bool Labelled, StatementPeriod Period)> found =
        [
            .. pages
                .SelectMany(page => page.Lines)
                .SelectMany(line => StatementDates.Range().Matches(line.Text)
                    .Select(PeriodOf)
                    .OfType<StatementPeriod>()
                    .Select(period => (line.Text.Contains("period", StringComparison.OrdinalIgnoreCase), period)))
        ];

        return OnlyOne(found.Where(range => range.Labelled)) ?? OnlyOne(found);
    }

    private static StatementPeriod? OnlyOne(IEnumerable<(bool Labelled, StatementPeriod Period)> ranges)
    {
        StatementPeriod[] distinct = [.. ranges.Select(range => range.Period).Distinct()];
        return distinct.Length == 1 ? distinct[0] : null;
    }

    private static StatementPeriod? PeriodOf(Match range)
    {
        if (StatementDates.ParseDate(range.Groups["first"].Value) is not { } first
            || StatementDates.ParseDate(range.Groups["last"].Value) is not { } last)
        {
            return null;
        }

        Result<StatementPeriod, StatementError> period = StatementPeriod.Create(first, last);
        return period.IsSuccess ? period.Value : null;
    }
}

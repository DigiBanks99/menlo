using Menlo.Lib.Budget;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// A figure behind a finding, by name. Amounts are in rand and changes in percent.
/// </summary>
public enum FactName
{
    /// <summary>What the line costs a month now.</summary>
    AMonthNow = 1,

    /// <summary>What it cost a month before: a year ago, or before the change.</summary>
    AMonthBefore = 2,

    /// <summary>How much more that is, in percent.</summary>
    RisePercent = 3,

    /// <summary>The inflation it is compared with, in percent.</summary>
    InflationPercent = 4,

    /// <summary>The part of a month's rise that inflation explains.</summary>
    InflationAMonth = 5,

    /// <summary>The rest of a month's rise.</summary>
    RestAMonth = 6,

    /// <summary>What going back to the level before saves a year, at today's prices.</summary>
    SavingAYear = 7,

    /// <summary>The amount at the start of a climb or before a jump.</summary>
    From = 8,

    /// <summary>The amount at the end of a climb or after a jump.</summary>
    To = 9,

    /// <summary>What was planned in the months that count.</summary>
    Planned = 10,

    /// <summary>What was recorded in them.</summary>
    Recorded = 11,

    /// <summary>How many months count.</summary>
    Months = 12,

    /// <summary>In how many of them exactly the plan was recorded.</summary>
    MonthsAsPlanned = 13
}

/// <summary>
/// Something the rules found in a year.
/// </summary>
/// <param name="Kind">What it is.</param>
/// <param name="Line">The line it is about, as the year's budget has it.</param>
/// <param name="Effect">Its effect in rand. For a line that goes well it is what is better than plan, so it can be below zero.</param>
/// <param name="Member">The member whose payments made most of a rise, or <see langword="null"/>.</param>
/// <param name="Facts">The figures behind it.</param>
public sealed record Finding(
    InsightKind Kind,
    HistoryLine Line,
    decimal Effect,
    UserId? Member,
    IReadOnlyDictionary<FactName, decimal> Facts)
{
    /// <summary>Gets the month a climb starts in, or <see langword="null"/> for the other kinds.</summary>
    public DateOnly? FromMonth { get; init; }

    /// <summary>Gets the month a climb ends in or a jump happened in, or <see langword="null"/> for the other kinds.</summary>
    public DateOnly? ToMonth { get; init; }

    /// <summary>Gets how a line that goes well compares with its plan, or <see langword="null"/> for the other kinds.</summary>
    public VarianceBand? Band { get; init; }

    /// <summary>Gets a figure, or <see langword="null"/> when this finding doesn't have it.</summary>
    /// <param name="name">The figure's name.</param>
    public decimal? this[FactName name] => Facts.TryGetValue(name, out decimal value) ? value : null;
}

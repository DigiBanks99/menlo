using System.Text.Json.Serialization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The kinds of change a proposal can hold.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProposalChangeKind
{
    /// <summary>A line's baseline amount from a month onwards.</summary>
    DatedChange = 1,

    /// <summary>An event line's amount in one month.</summary>
    EventAmount = 2,

    /// <summary>A rise or fall in a line's amount from a trigger's month onwards.</summary>
    ConditionalChange = 3,

    /// <summary>A line that exists only inside the proposal until it is committed.</summary>
    NewLine = 4,

    /// <summary>Who pays for a line from a month onwards.</summary>
    PayersChange = 5,

    /// <summary>A line's amount in one month only, on top of what its plan works out.</summary>
    Override = 6,

    /// <summary>A rise or fall in a line's amount from a month onwards, planned again every year.</summary>
    YearlyChange = 7,

    /// <summary>A rise or fall in a line's amount in chosen months only, the same ones every year.</summary>
    SeasonalVariation = 8,

    /// <summary>The share of a line that belongs to a rental unit from a month onwards.</summary>
    RentalShareChange = 9,

    /// <summary>What a line plans as a percentage of another line or of a payslip's gross pay, or that it no longer does.</summary>
    PercentageChange = 10,

    /// <summary>A trigger that exists only inside the proposal until it is committed.</summary>
    NewTrigger = 11,

    /// <summary>A trigger of the plan in another month, under another name, or both.</summary>
    TriggerChange = 12,

    /// <summary>That a line no longer has a change the plan holds: an override, an event amount, a yearly change, a
    /// seasonal variation, or what follows a trigger.</summary>
    Removal = 13,

    /// <summary>Who pays for a line from a trigger's month onwards.</summary>
    TriggeredPayers = 14,

    /// <summary>A rental unit's share of an expense line from a trigger's month onwards.</summary>
    TriggeredRentalShare = 15
}

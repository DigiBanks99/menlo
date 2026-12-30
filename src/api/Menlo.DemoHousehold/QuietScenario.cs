namespace Menlo.DemoHousehold;

/// <summary>
/// Something in the household that must not give an insight, except that it goes well where that is true.
/// </summary>
public enum QuietScenario
{
    /// <summary>A line has one expensive month.</summary>
    OneExpensiveMonth = 1,

    /// <summary>A line is higher every winter, and the plan has a seasonal variation for it.</summary>
    PlannedSeason = 2,

    /// <summary>A variable line swings up and down.</summary>
    OnlySwings = 3,

    /// <summary>A line rises by exactly inflation.</summary>
    ExactlyInflation = 4,

    /// <summary>Another member pays a line from this year, and the total stays the same.</summary>
    AnotherMemberPays = 5,

    /// <summary>A line is new, so there isn't enough history.</summary>
    NewLine = 6,

    /// <summary>A line has a large payment in a month that the statements don't cover.</summary>
    UncoveredMonth = 7,

    /// <summary>A line has an amount planned and nothing recorded.</summary>
    PlannedNotRecorded = 8
}

/// <summary>
/// Where a quiet scenario is.
/// </summary>
/// <param name="Scenario">The scenario.</param>
/// <param name="YearsAgo">The year it is in: 0 is the current year.</param>
/// <param name="Line">The line it is on.</param>
public sealed record QuietCase(QuietScenario Scenario, int YearsAgo, string Line);

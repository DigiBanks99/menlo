using Menlo.Lib.Home;
using Shouldly;

namespace Menlo.Lib.Tests.Home;

public sealed class TaskAgeTests
{
    [Test]
    [Arguments("2026-07-01", "2026-07-31", TaskLevel.WhenYouHaveTime)]
    [Arguments("2026-07-31", "2026-07-01", TaskLevel.WhenYouHaveTime)]
    [Arguments("2026-07-31", "2026-08-01", TaskLevel.DoSoon)]
    [Arguments("2026-07-01", "2026-08-31", TaskLevel.DoSoon)]
    [Arguments("2026-07-31", "2026-09-01", TaskLevel.Problem)]
    [Arguments("2025-12-31", "2026-01-01", TaskLevel.DoSoon)]
    [Arguments("2025-11-30", "2026-01-01", TaskLevel.Problem)]
    [Arguments("2024-07-15", "2026-07-15", TaskLevel.Problem)]
    [Arguments("2026-08-01", "2026-07-31", TaskLevel.WhenYouHaveTime)]
    [Arguments("2027-01-01", "2026-12-31", TaskLevel.WhenYouHaveTime)]
    public void ATaskIsMorePressingTheOlderItsMonthIs(string month, string today, TaskLevel level) =>
        TaskAge.LevelOf(Day(month), Day(today)).ShouldBe(level);

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd");
}

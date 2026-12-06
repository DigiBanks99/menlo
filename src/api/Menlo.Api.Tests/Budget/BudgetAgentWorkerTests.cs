using Menlo.Api.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// When the nightly run is next due, by South African time.
/// </summary>
public sealed class BudgetAgentWorkerTests
{
    private static readonly TimeOnly TwoAm = new(2, 0);

    [Test]
    public void BeforeTwoLocalTheRunIsDueTodayAtTwoLocal()
    {
        // 23:30 UTC is 01:30 the next day in Johannesburg (UTC+2)
        DateTimeOffset now = new(2026, 5, 10, 23, 30, 0, TimeSpan.Zero);

        DateTimeOffset due = BudgetAgentWorker.NextRun(now, TwoAm);

        due.ShouldBe(new DateTimeOffset(2026, 5, 11, 0, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public void AfterTwoLocalTheRunIsDueTomorrowAtTwoLocal()
    {
        DateTimeOffset now = new(2026, 5, 10, 10, 0, 0, TimeSpan.Zero);

        DateTimeOffset due = BudgetAgentWorker.NextRun(now, TwoAm);

        due.ShouldBe(new DateTimeOffset(2026, 5, 11, 0, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public void AtExactlyTwoLocalTheNextRunIsTomorrow()
    {
        DateTimeOffset now = new(2026, 5, 11, 0, 0, 0, TimeSpan.Zero);

        DateTimeOffset due = BudgetAgentWorker.NextRun(now, TwoAm);

        due.ShouldBe(new DateTimeOffset(2026, 5, 12, 0, 0, 0, TimeSpan.Zero));
    }
}

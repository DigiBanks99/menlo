using Menlo.Lib.Budget;
using Shouldly;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The problems a year has: the nets that go below zero in an open month, read by rules.
/// </summary>
public sealed class QueuedProblemTests
{
    private static readonly decimal[] Flat = [.. Enumerable.Repeat(0m, 12)];

    [Test]
    public void EveryNetThatGoesNegativeIsAProblemWithItsFirstNegativeMonth()
    {
        YearNets nets = new(2027, 3,
        [
            new YearNet(UserId(), "Ann", Flat, Flat, 6),
            new YearNet(UserId(), "Wilma", Flat, Flat, null),
            new YearNet(null, YearNets.HouseholdName, Flat, Flat, 4)
        ]);

        IReadOnlyList<QueuedProblem> problems = QueuedProblem.From(nets);

        problems.ShouldBe([new QueuedProblem("Ann", 6), new QueuedProblem(YearNets.HouseholdName, 4)]);
    }

    [Test]
    public void ThereAreNoProblemsWhileEveryNetStaysAtZeroOrAbove() =>
        QueuedProblem.From(new YearNets(2027, 1, [new YearNet(null, YearNets.HouseholdName, Flat, Flat, null)])).ShouldBeEmpty();

    private static Menlo.Lib.Common.ValueObjects.UserId UserId() => Menlo.Lib.Common.ValueObjects.UserId.NewId();
}

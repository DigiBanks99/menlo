using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights.Enums;
using Menlo.Lib.Insights.ValueObjects;

namespace Menlo.Lib.Insights.Entities;

/// <summary>
/// A run of Insights that has ended: one of a night, for every year, or one that a member asked for, for one year.
/// </summary>
public sealed class InsightsRun : IAggregateRoot<InsightsRunId>, IAuditable
{
    private AuditInfo _audit;

    private InsightsRun(
        InsightsRunId id,
        DateOnly? night,
        int? askedYear,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        InsightsRunOutcome outcome,
        IReadOnlyList<int> years)
    {
        Id = id;
        Night = night;
        AskedYear = askedYear;
        StartedAt = startedAt;
        EndedAt = endedAt;
        Outcome = outcome;
        Years = years;
    }

    /// <summary>
    /// Gets the unique identifier.
    /// </summary>
    public InsightsRunId Id { get; }

    /// <summary>
    /// Gets the day the night's work was due on, or <see langword="null"/> when a member asked for the run.
    /// </summary>
    public DateOnly? Night { get; }

    /// <summary>
    /// Gets the year a member asked for, or <see langword="null"/> for a run of a night.
    /// </summary>
    public int? AskedYear { get; }

    /// <summary>
    /// Gets when it started.
    /// </summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>
    /// Gets when it ended.
    /// </summary>
    public DateTimeOffset EndedAt { get; }

    /// <summary>
    /// Gets how it ended.
    /// </summary>
    public InsightsRunOutcome Outcome { get; }

    /// <summary>
    /// Gets the years it worked out, in that order. The years it skipped or didn't get to aren't in it.
    /// </summary>
    public IReadOnlyList<int> Years { get; }

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <summary>
    /// Records a night's run.
    /// </summary>
    /// <param name="night">The day the night's work was due on.</param>
    /// <param name="startedAt">When it started.</param>
    /// <param name="endedAt">When it ended.</param>
    /// <param name="outcome">How it ended.</param>
    /// <param name="years">The years it worked out.</param>
    public static InsightsRun OfNight(DateOnly night, DateTimeOffset startedAt, DateTimeOffset endedAt, InsightsRunOutcome outcome, IReadOnlyList<int> years) =>
        new(InsightsRunId.NewId(), night, null, startedAt, endedAt, outcome, years);

    /// <summary>
    /// Records a run that a member asked for.
    /// </summary>
    /// <param name="year">The year they asked for.</param>
    /// <param name="startedAt">When it started.</param>
    /// <param name="endedAt">When it ended.</param>
    /// <param name="outcome">How it ended.</param>
    /// <param name="years">The years it worked out.</param>
    public static InsightsRun Asked(int year, DateTimeOffset startedAt, DateTimeOffset endedAt, InsightsRunOutcome outcome, IReadOnlyList<int> years) =>
        new(InsightsRunId.NewId(), null, year, startedAt, endedAt, outcome, years);

    /// <summary>
    /// Whether Insights is due on a night. A run that a member asked for doesn't count, because it is for one year.
    /// </summary>
    /// <param name="last">The last night whose run was completed, or <see langword="null"/> when there is none.</param>
    /// <param name="night">The night.</param>
    /// <param name="everyDays">How many calendar days there are from one run to the next.</param>
    public static bool IsDue(DateOnly? last, DateOnly night, int everyDays) =>
        last is not { } completed || night.DayNumber - completed.DayNumber >= everyDays;

    /// <summary>
    /// Whether it ended before it got to a year.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    public bool LeftOut(int year) => Outcome != InsightsRunOutcome.Completed && !Years.Contains(year);

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}

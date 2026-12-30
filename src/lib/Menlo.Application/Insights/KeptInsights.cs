using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Menlo.Lib.Insights.Enums;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Insights;

/// <summary>
/// How the insights of a year stand.
/// </summary>
/// <param name="WorkedOutAt">When they were worked out, or <see langword="null"/> when none are kept.</param>
/// <param name="LastTryFailed">Whether the last run that should have worked them out ended before it did.</param>
public sealed record KeptState(DateTimeOffset? WorkedOutAt, bool LastTryFailed);

/// <summary>
/// The results that runs of Insights kept, and the runs.
/// </summary>
/// <param name="context">Where they are kept.</param>
public sealed class KeptInsights(IInsightsContext context)
{
    /// <summary>
    /// Reads what is kept of every year, by year.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<IReadOnlyDictionary<int, YearInsights>> AllAsync(CancellationToken cancellationToken) =>
        await context.YearInsights.AsNoTracking().ToDictionaryAsync(year => year.Id, cancellationToken);

    /// <summary>
    /// Keeps a year's result in the place of the one before it.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="fingerprint">The fingerprint of what it was worked out from.</param>
    /// <param name="at">When it was worked out.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public async Task KeepAsync(YearResult result, string fingerprint, DateTimeOffset at, CancellationToken cancellationToken)
    {
        if (await context.YearInsights.SingleOrDefaultAsync(year => year.Id == result.Verdict.Year, cancellationToken) is { } kept)
        {
            kept.Replace(result, fingerprint, at);
        }
        else
        {
            context.YearInsights.Add(YearInsights.Of(result, fingerprint, at));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Records a run that ended.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public async Task RecordAsync(InsightsRun run, CancellationToken cancellationToken)
    {
        context.InsightsRuns.Add(run);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Reads the last night whose run was completed.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The night, or <see langword="null"/> when there is none.</returns>
    public async Task<DateOnly?> LastNightAsync(CancellationToken cancellationToken) =>
        await context.InsightsRuns.Where(run => run.Outcome == InsightsRunOutcome.Completed).MaxAsync(run => run.Night, cancellationToken);

    /// <summary>
    /// Reads how a year stands.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<KeptState> StateAsync(int year, CancellationToken cancellationToken)
    {
        DateTimeOffset? at = await context.YearInsights
            .Where(kept => kept.Id == year)
            .Select(kept => (DateTimeOffset?)kept.WorkedOutAt)
            .SingleOrDefaultAsync(cancellationToken);
        InsightsRun? last = await context.InsightsRuns
            .AsNoTracking()
            .Where(run => run.AskedYear == year || run.Night != null)
            .OrderByDescending(run => run.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);

        return new KeptState(at, last?.LeftOut(year) ?? false);
    }
}

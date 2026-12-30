using Menlo.Application.Insights.EntityConfigurations;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Menlo.Application.Insights;

/// <summary>
/// The stories that members put away for the whole household.
/// </summary>
/// <param name="context">Where they are kept.</param>
public sealed class PutAwayInsights(IInsightsContext context)
{
    /// <summary>
    /// Reads what was put away in a year. A story that matters more by now isn't away any more, which
    /// <see cref="PutAwayInsight.Hides"/> says.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<IReadOnlyList<PutAwayInsight>> OfYearAsync(int year, CancellationToken cancellationToken) =>
        await context.PutAwayInsights.AsNoTracking().Where(insight => insight.Year == year).ToListAsync(cancellationToken);

    /// <summary>
    /// Puts a story away. Nothing changes when it is away already.
    /// </summary>
    /// <param name="year">The calendar year it is of.</param>
    /// <param name="story">The story.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public async Task PutAwayAsync(int year, Story story, CancellationToken cancellationToken)
    {
        PutAwayInsight? found = await context.PutAwayInsights.SingleOrDefaultAsync(insight => insight.Year == year && insight.Key == story.Key, cancellationToken);
        if (found is null)
        {
            found = PutAwayInsight.Of(year, story);
            context.PutAwayInsights.Add(found);
        }
        else if (!found.Hides(year, story))
        {
            found.PutAwayAgain(story.Effect);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsAwayAlready(exception))
        {
            // Someone else put it away between the read and the save, which is what was asked for
            context.PutAwayInsights.Entry(found).State = EntityState.Detached;
        }
    }

    /// <summary>
    /// Brings a story back. Nothing changes when it isn't away.
    /// </summary>
    /// <param name="year">The calendar year it is of.</param>
    /// <param name="key">The story's key.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public async Task BringBackAsync(int year, string key, CancellationToken cancellationToken) =>
        await context.PutAwayInsights.Where(insight => insight.Year == year && insight.Key == key).ExecuteDeleteAsync(cancellationToken);

    private static bool IsAwayAlready(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: PutAwayInsightEntityTypeConfiguration.StoryIndexName
        };
}

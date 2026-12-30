using Menlo.Lib.Insights.Entities;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Insights;

public interface IInsightsContext
{
    /// <summary>The stories that members put away.</summary>
    DbSet<PutAwayInsight> PutAwayInsights { get; }

    /// <summary>The result of each year, as it was worked out last.</summary>
    DbSet<YearInsights> YearInsights { get; }

    /// <summary>The runs that worked them out.</summary>
    DbSet<InsightsRun> InsightsRuns { get; }

    /// <summary>What the model wrote for the stories.</summary>
    DbSet<KeptText> KeptTexts { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

using Menlo.Lib.Insights.Entities;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Insights;

public interface IInsightsContext
{
    /// <summary>The stories that members put away.</summary>
    DbSet<PutAwayInsight> PutAwayInsights { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

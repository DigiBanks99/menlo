using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Insights;
using Menlo.Lib.Insights;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The Insights page: how a year is going or went, and why. It answers 404 while <c>Features:Budget</c> is off.
/// </summary>
internal static class InsightsEndpoints
{
    public static IEndpointRouteBuilder MapInsightsPage(this IEndpointRouteBuilder app)
    {
        app.MapGet(InsightsQuery.Path, Page).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);
        return app;
    }

    private static async Task<RazorComponentResult<InsightsPage>> Page(
        HttpContext context,
        [FromServices] HouseholdHistoryQuery query,
        [FromServices] IInflationRates inflation,
        [FromServices] MemberHandlers members,
        CancellationToken cancellationToken)
    {
        HouseholdHistory history = await query.ReadAsync(cancellationToken);
        InsightsQuery state = InsightsQuery.From(context.Request);
        HistoryYear? year = InsightsPageModel.YearOf(history, state);

        return Render.Page<InsightsPage>(
            context,
            InsightsPageModel.Of(
                history,
                year,
                year is null ? null : await inflation.OnAsync(history.LastCoveredDay(year.Year), cancellationToken),
                await members.ListAsync(cancellationToken),
                state,
                InsightsRegion.IsPicked(context.Request)));
    }
}

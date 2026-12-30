using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Insights;
using Menlo.Api.Ui.Errors;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The Insights page: how a year is going or went, and why. It answers 404 while <c>Features:Budget</c> is off. Whoever
/// may see it may also put a story away, because that changes no plan and can be undone.
/// </summary>
internal static class InsightsEndpoints
{
    public static IEndpointRouteBuilder MapInsightsPage(this IEndpointRouteBuilder app)
    {
        app.MapGet(InsightsQuery.Path, Page).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);
        app.MapGet($"{LineFiguresLink.Path}/{{lineId:guid}}", Line).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);
        app.MapPost($"{InsightsQuery.Path}/{{year:int}}/put-away", PutAway).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);
        app.MapPost($"{InsightsQuery.Path}/{{year:int}}/bring-back", BringBack).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);
        app.MapPost($"{InsightsQuery.Path}/{{year:int}}/runs", StartRun).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);
        app.MapGet(InsightsRunModel.LatestPath, LatestRun).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);
        return app;
    }

    private static async Task<RazorComponentResult<InsightsPage>> Page(
        HttpContext context,
        [FromServices] InsightsReader reader,
        [FromServices] MemberHandlers members,
        CancellationToken cancellationToken)
    {
        HouseholdHistory history = await reader.HistoryAsync(cancellationToken);
        InsightsQuery state = InsightsQuery.From(context.Request);

        return Render.Page<InsightsPage>(
            context,
            InsightsPageModel.Of(
                history,
                InsightsPageModel.YearOf(history, state) is { } year ? await reader.ShowAsync(history, year, cancellationToken) : null,
                await members.ListAsync(cancellationToken),
                state,
                InsightsRegion.IsPicked(context.Request)));
    }

    private static async Task<IResult> Line(
        HttpContext context,
        Guid lineId,
        [FromServices] InsightsReader reader,
        CancellationToken cancellationToken)
    {
        HouseholdHistory history = await reader.HistoryAsync(cancellationToken);
        return await reader.LineAsync(history, new LineId(lineId), cancellationToken) is { } figures
            ? Render.Page<LineFiguresPage>(context, LineFiguresPageModel.Of(figures, LineFiguresLink.BackFrom(context.Request)))
            : Render.Page<NotFoundPage>(context, statusCode: StatusCodes.Status404NotFound);
    }

    // Works the year out in the background and answers at once
    private static IResult StartRun(HttpContext context, int year, [FromServices] InsightsRuns runs)
    {
        runs.StartOrJoin(year);

        return HxRequest.IsFragment(context.Request)
            ? Render.Fragment<InsightsRunRegion>(InsightsRunModel.Going(year))
            : Results.LocalRedirect(new InsightsQuery(year).Url());
    }

    // The page asks this while a run is going, and keeps what it has until that has ended
    private static async Task<IResult> LatestRun(
        HttpContext context,
        int year,
        [FromServices] InsightsReader reader,
        CancellationToken cancellationToken)
    {
        InsightsRunModel run = await reader.RunAsync(year, cancellationToken);
        if (run.IsGoing)
        {
            return Results.NoContent();
        }

        new HxResponse().Raise(UiEvents.InsightsWorkedOut).Apply(context.Response);
        return Render.Fragment<InsightsRunRegion>(run);
    }

    private static Task<IResult> PutAway(
        HttpContext context,
        int year,
        [FromServices] InsightsReader reader,
        CancellationToken cancellationToken) =>
        ChangeAsync(context, year, away: true, reader, cancellationToken);

    private static Task<IResult> BringBack(
        HttpContext context,
        int year,
        [FromServices] InsightsReader reader,
        CancellationToken cancellationToken) =>
        ChangeAsync(context, year, away: false, reader, cancellationToken);

    private static async Task<IResult> ChangeAsync(
        HttpContext context,
        int year,
        bool away,
        InsightsReader reader,
        CancellationToken cancellationToken)
    {
        const string Changed = "This has changed since you opened it.";

        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        InsightsQuery state = InsightsQuery.From(context.Request) with { Year = year };
        HouseholdHistory history = await reader.HistoryAsync(cancellationToken);
        if (history.CoveredYears.FirstOrDefault(covered => covered.Year == year) is not { } shown)
        {
            Flash.Set(context, Changed, MnlTone.Warning);
            return Navigate.To(context, InsightsQuery.Path);
        }

        YearStories stories = await reader.StoriesAsync(history, shown, cancellationToken);
        Story? story = stories.Result.Stories.FirstOrDefault(story => story.Key == form["key"] && PutAwayInsight.IsFor(story));
        if (story is not null)
        {
            stories = await reader.ChangeAsync(stories, story, away, cancellationToken);
        }

        if (!HxRequest.IsFragment(context.Request))
        {
            Flash.Set(context, story is null ? Changed : away ? InsightsUndo.PutAway : "Brought back.", story is null ? MnlTone.Warning : MnlTone.Success);
            return Results.LocalRedirect(state.Url());
        }

        if (story is null)
        {
            new HxResponse().Toast(Changed, MnlTone.Warning).Apply(context.Response);
        }

        // A reload then shows the same tab, also when its last story was put away
        context.Response.Headers["HX-Replace-Url"] = state.Url();

        return Render.Fragment<InsightsStoriesRegion>(InsightsStories.Of(history, stories, state) with
        {
            FocusTitle = true,
            Undo = away && story is not null ? new InsightsUndo(state.BringBackUrl(), story.Key) : null
        });
    }
}

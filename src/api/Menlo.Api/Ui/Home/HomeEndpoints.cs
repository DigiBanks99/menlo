using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Menlo.Api.Ui.Home;

internal static class HomeEndpoints
{
    public static IEndpointRouteBuilder MapHomePage(this IEndpointRouteBuilder app)
    {
        app.MapGet("/", Page);
        return app;
    }

    private static async Task<RazorComponentResult<HomePage>> Page(
        HttpContext context,
        [FromServices] IConfiguration configuration,
        [FromServices] BudgetViewHandlers views,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        DateOnly today = BudgetCalendar.Today(time.GetUtcNow());
        if (!configuration.GetValue<bool>(PageContext.BudgetFeatureFlag))
        {
            return Render.Page<HomePage>(context, HomePageModel.SwitchedOff(today));
        }

        // The current month is always a month, so the only refusal is a year without a budget
        Result<ExpectedNets, BudgetError> nets = await views.GetExpectedNetsAsync(today.Year, today.Month, cancellationToken);

        return Render.Page<HomePage>(context, nets.IsSuccess
            ? HomePageModel.Of(today, nets.Value, HomeQuery.From(context.Request), HomeRegion.IsChoice(context.Request))
            : HomePageModel.WithoutBudget(today));
    }
}

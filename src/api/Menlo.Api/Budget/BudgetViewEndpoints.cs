using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for a budget's personal and household views. Like the other budget endpoints, they answer 404
/// while <c>Features:Budget</c> is off, and every signed-in member may read every view.
/// </summary>
public static class BudgetViewEndpoints
{
    public static IHostApplicationBuilder AddMenloBudgetViews(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<BudgetViewHandlers>();
        builder.Services.AddScoped<RentalViewHandlers>();
        return builder;
    }

    public static RouteGroupBuilder MapBudgetViewEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder views = api
            .MapGroup("/budgets/{year:int}/views")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        views
            .MapGet("/household", GetHousehold)
            .WithName("GetBudgetHouseholdView")
            .WithSummary("Reads the household view of a year: the sum of the members' views, with net pay and other income as its income, and each member's net.")
            .Produces<BudgetViewDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        views
            .MapGet("/members/{userId:guid}", GetMember)
            .WithName("GetBudgetMemberView")
            .WithSummary("Reads a member's personal view of a year: their payslips, other income, share of the lines by who pays, and net.")
            .Produces<BudgetViewDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        views
            .MapGet("/rental-units/{rentalUnitId:guid}", GetRentalUnit)
            .WithName("GetBudgetRentalUnitView")
            .WithSummary("Reads a rental unit's view of a year: per month, its utility recovery income less its rental shares of expenses, planned, actual and judged.")
            .Produces<RentalViewDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> GetRentalUnit(
        int year,
        Guid rentalUnitId,
        [FromServices] RentalViewHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<RentalViewDto, BudgetError> view = await handlers.GetAsync(year, rentalUnitId, cancellationToken);
        if (view.IsSuccess)
        {
            return Results.Ok(view.Value);
        }

        return view.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(view.Error, "The year has no budget", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(view.Error, "There is no such rental unit", StatusCodes.Status404NotFound)
        };
    }

    private static async Task<IResult> GetHousehold(
        int year,
        [FromServices] BudgetViewHandlers handlers,
        CancellationToken cancellationToken) =>
        ToResult(await handlers.GetHouseholdAsync(year, cancellationToken));

    private static async Task<IResult> GetMember(
        int year,
        Guid userId,
        [FromServices] BudgetViewHandlers handlers,
        CancellationToken cancellationToken) =>
        ToResult(await handlers.GetMemberAsync(year, userId, cancellationToken));

    private static IResult ToResult(Result<BudgetViewDto, BudgetError> view)
    {
        if (view.IsSuccess)
        {
            return Results.Ok(view.Value);
        }

        return view.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(view.Error, "The year has no budget", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(view.Error, "There is no such member", StatusCodes.Status404NotFound)
        };
    }
}

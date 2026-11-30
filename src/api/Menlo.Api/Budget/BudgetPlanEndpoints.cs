using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for a budget's plan: committing monthly amounts to its lines, overriding one month of a line,
/// and reading what they plan. Like
/// the other budget endpoints, they answer 404 while <c>Features:Budget</c> is off.
/// </summary>
public static class BudgetPlanEndpoints
{
    public static IHostApplicationBuilder AddMenloBudgetPlan(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<BudgetPlanHandlers>();
        return builder;
    }

    public static RouteGroupBuilder MapBudgetPlanEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder budgets = api
            .MapGroup("/budgets/{year:int}")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        budgets.MapPost("/commits", Commit)
            .WithName("CommitBudgetAmounts")
            .WithSummary("Commits monthly amounts to lines from a month onwards, and recalculates their planned amounts from the current month to December.")
            .Produces<CommitDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapPut("/lines/{lineId:guid}/overrides/{month:int}", Override)
            .WithName("OverrideBudgetLineMonth")
            .WithSummary("Overrides one month of a line, the current month or later. The override survives later recalculations, and the calculated amount beneath it is kept.")
            .Produces<OverrideDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapGet("/plan", GetPlan)
            .WithName("GetBudgetPlan")
            .WithSummary("Gets a year's categories, their lines and each line's planned amount for each month, with each category's set-up state.")
            .Produces<PlanDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> Commit(
        int year,
        CommitRequest request,
        BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<CommitDto, BudgetError> committed = await handlers.CommitAsync(year, request, cancellationToken);
        if (committed.IsSuccess)
        {
            return Results.Ok(committed.Value);
        }

        return committed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(committed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            CommitMonthFrozenError or LineNotFoundError =>
                BudgetEndpoints.Problem(committed.Error, "The amounts can't be committed", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(committed.Error, "The amounts can't be committed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Override(
        int year,
        Guid lineId,
        int month,
        OverrideRequest request,
        BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<OverrideDto, BudgetError> overridden = await handlers.OverrideAsync(year, lineId, month, request, cancellationToken);
        if (overridden.IsSuccess)
        {
            return Results.Ok(overridden.Value);
        }

        return overridden.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(overridden.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(overridden.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            OverrideMonthFrozenError =>
                BudgetEndpoints.Problem(overridden.Error, "The month can't be overridden", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(overridden.Error, "The month can't be overridden", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> GetPlan(int year, BudgetPlanHandlers handlers, CancellationToken cancellationToken)
    {
        PlanDto? plan = await handlers.GetAsync(year, cancellationToken);

        return plan is null
            ? BudgetEndpoints.Problem(new BudgetNotFoundError(year), "The year has no budget", StatusCodes.Status404NotFound)
            : Results.Ok(plan);
    }
}

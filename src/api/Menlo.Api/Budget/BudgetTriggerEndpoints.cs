using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for a budget's triggers: things expected to happen, with a month that can move. Like the other
/// budget endpoints, they answer 404 while <c>Features:Budget</c> is off.
/// </summary>
public static class BudgetTriggerEndpoints
{
    public static IHostApplicationBuilder AddMenloBudgetTriggers(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<BudgetTriggerHandlers>();
        return builder;
    }

    public static RouteGroupBuilder MapBudgetTriggerEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder triggers = api
            .MapGroup("/budgets/{year:int}/triggers")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        triggers.MapGet("/", List)
            .WithName("ListBudgetTriggers")
            .WithSummary("Lists a year's triggers, earliest month first.")
            .Produces<IReadOnlyList<TriggerDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        triggers.MapPost("/", Add)
            .WithName("AddBudgetTrigger")
            .WithSummary("Adds a trigger that is still expected, in the current month or a later one.")
            .Produces<TriggerDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        triggers.MapPatch("/{triggerId:guid}", Update)
            .WithName("UpdateBudgetTrigger")
            .WithSummary("Renames a trigger, moves it to the current month or a later one, or both.")
            .Produces<TriggerDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        triggers.MapPost("/{triggerId:guid}/realize", Realize)
            .WithName("RealizeBudgetTrigger")
            .WithSummary("Marks a trigger as happened. Its month stays where it is and the plan doesn't change.")
            .Produces<TriggerDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        triggers.MapDelete("/{triggerId:guid}", Remove)
            .WithName("RemoveBudgetTrigger")
            .WithSummary("Removes a trigger. A trigger with conditional changes can't be removed: remove its changes first.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    private static async Task<IResult> List(int year, [FromServices] BudgetTriggerHandlers handlers, CancellationToken cancellationToken)
    {
        IReadOnlyList<TriggerDto>? triggers = await handlers.ListAsync(year, cancellationToken);

        return triggers is null
            ? BudgetEndpoints.Problem(new BudgetNotFoundError(year), "The year has no budget", StatusCodes.Status404NotFound)
            : Results.Ok(triggers);
    }

    private static async Task<IResult> Add(
        int year,
        AddTriggerRequest request,
        [FromServices] BudgetTriggerHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<TriggerDto, BudgetError> added = await handlers.AddAsync(year, request, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/triggers/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(added.Error, "The year has no budget", StatusCodes.Status404NotFound),
            TriggerMonthFrozenError =>
                BudgetEndpoints.Problem(added.Error, "The trigger can't be added", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The trigger can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Update(
        int year,
        Guid triggerId,
        UpdateTriggerRequest request,
        [FromServices] BudgetTriggerHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<TriggerDto, BudgetError> updated = await handlers.UpdateAsync(year, triggerId, request, cancellationToken);
        if (updated.IsSuccess)
        {
            return Results.Ok(updated.Value);
        }

        return updated.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(updated.Error, "The year has no budget", StatusCodes.Status404NotFound),
            TriggerNotFoundError => BudgetEndpoints.Problem(updated.Error, "The budget has no such trigger", StatusCodes.Status404NotFound),
            TriggerMonthFrozenError =>
                BudgetEndpoints.Problem(updated.Error, "The trigger can't be changed", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(updated.Error, "The trigger can't be changed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Realize(
        int year,
        Guid triggerId,
        [FromServices] BudgetTriggerHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<TriggerDto, BudgetError> realized = await handlers.RealizeAsync(year, triggerId, cancellationToken);

        return realized.IsSuccess
            ? Results.Ok(realized.Value)
            : realized.Error switch
            {
                BudgetNotFoundError => BudgetEndpoints.Problem(realized.Error, "The year has no budget", StatusCodes.Status404NotFound),
                _ => BudgetEndpoints.Problem(realized.Error, "The budget has no such trigger", StatusCodes.Status404NotFound)
            };
    }

    private static async Task<IResult> Remove(
        int year,
        Guid triggerId,
        [FromServices] BudgetTriggerHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveAsync(year, triggerId, cancellationToken);

        return removed.IsSuccess
            ? Results.NoContent()
            : removed.Error switch
            {
                BudgetNotFoundError => BudgetEndpoints.Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
                TriggerHasEffectsError =>
                    BudgetEndpoints.Problem(removed.Error, "The trigger can't be removed", StatusCodes.Status409Conflict),
                _ => BudgetEndpoints.Problem(removed.Error, "The budget has no such trigger", StatusCodes.Status404NotFound)
            };
    }
}

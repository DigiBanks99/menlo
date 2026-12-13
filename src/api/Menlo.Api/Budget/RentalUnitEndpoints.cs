using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for the household's rental units. A rental unit belongs to the household, not to a budget, so
/// they aren't under a year. They answer 404 while <c>Features:Budget</c> is off, and every signed-in member may use
/// them.
/// </summary>
public static class RentalUnitEndpoints
{
    public static IHostApplicationBuilder AddMenloRentalUnits(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<RentalUnitHandlers>();
        builder.Services.AddScoped<RentalTaxYearHandlers>();
        return builder;
    }

    public static RouteGroupBuilder MapRentalUnitEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder units = api
            .MapGroup("/rental-units")
            .WithTags("Rental units")
            .RequireBudgetFeature();

        units
            .MapPost("/", Create)
            .WithName("CreateRentalUnit")
            .WithSummary("Adds a rental unit to the household. Its name is its own, ignoring case.")
            .Produces<RentalUnitDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        units
            .MapGet("/", List)
            .WithName("ListRentalUnits")
            .WithSummary("Lists the household's rental units, by name.")
            .Produces<IReadOnlyList<RentalUnitDto>>();

        units
            .MapGet("/{id:guid}", Get)
            .WithName("GetRentalUnit")
            .WithSummary("Gets a rental unit.")
            .Produces<RentalUnitDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        units
            .MapPatch("/{id:guid}", Update)
            .WithName("UpdateRentalUnit")
            .WithSummary("Renames a rental unit. Its identity never changes, and its name is its own, ignoring case.")
            .Produces<RentalUnitDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        units
            .MapGet("/{id:guid}/tax-years/{startYear:int}", GetTaxYear)
            .WithName("GetRentalUnitTaxYear")
            .WithSummary("Reads a rental unit's rental profit for a tax year, March to February: each month with its amount and whether it is actual, planned or projected, and the total.")
            .Produces<RentalTaxYearDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> GetTaxYear(
        Guid id,
        int startYear,
        [FromServices] RentalTaxYearHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<RentalTaxYearDto, BudgetError> report = await handlers.GetAsync(id, startYear, cancellationToken);
        if (report.IsSuccess)
        {
            return Results.Ok(report.Value);
        }

        return report.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(report.Error, "The tax year's first year has no budget", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(report.Error, "There is no such rental unit", StatusCodes.Status404NotFound)
        };
    }

    private static async Task<IResult> Create(
        CreateRentalUnitRequest request,
        [FromServices] RentalUnitHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<RentalUnitDto, BudgetError> created = await handlers.CreateAsync(request.Name, cancellationToken);
        return created.IsSuccess
            ? Results.Created($"/api/rental-units/{created.Value.Id}", created.Value)
            : Problem(created.Error, "The rental unit can't be added");
    }

    private static async Task<IResult> List([FromServices] RentalUnitHandlers handlers, CancellationToken cancellationToken) =>
        Results.Ok(await handlers.ListAsync(cancellationToken));

    private static async Task<IResult> Get(Guid id, [FromServices] RentalUnitHandlers handlers, CancellationToken cancellationToken) =>
        await handlers.GetAsync(id, cancellationToken) is { } unit
            ? Results.Ok(unit)
            : Problem(new RentalUnitNotFoundError(new RentalUnitId(id)), "There is no such rental unit");

    private static async Task<IResult> Update(
        Guid id,
        UpdateRentalUnitRequest request,
        [FromServices] RentalUnitHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<RentalUnitDto, BudgetError> updated = await handlers.UpdateAsync(id, request.Name, cancellationToken);

        return updated.IsSuccess ? Results.Ok(updated.Value) : Problem(updated.Error, "The rental unit can't be changed");
    }

    private static IResult Problem(BudgetError error, string title) => error switch
    {
        RentalUnitNotFoundError => BudgetEndpoints.Problem(error, "There is no such rental unit", StatusCodes.Status404NotFound),
        RentalUnitNameTakenError => BudgetEndpoints.Problem(error, "The name is taken", StatusCodes.Status409Conflict),
        _ => BudgetEndpoints.Problem(error, title, StatusCodes.Status400BadRequest)
    };
}

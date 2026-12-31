using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for a budget's payslips. Like the other budget endpoints, they answer 404 while
/// <c>Features:Budget</c> is off, and every signed-in member may use them.
/// </summary>
public static class PayslipEndpoints
{
    public static IHostApplicationBuilder AddMenloPayslips(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<PayslipHandlers>();
        builder.Services.AddScoped<PayslipTaxHandlers>();
        builder.Services.AddScoped<PayslipPackageHandlers>();
        builder.Services.AddScoped<PayslipHourlyHandlers>();
        return builder;
    }

    public static RouteGroupBuilder MapPayslipEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder payslips = api
            .MapGroup("/budgets/{year:int}/payslips")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        payslips
            .MapPost("/", Add)
            .WithName("AddBudgetPayslip")
            .WithSummary("Adds a payslip for a member to a year's budget, with its net pay line. A member's payslip names are their own in the budget, ignoring case.")
            .Produces<PayslipDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        payslips
            .MapGet("/{payslipId:guid}", Get)
            .WithName("GetBudgetPayslip")
            .WithSummary("Reads a payslip with what its net pay plans and its taxable income, month by month.")
            .Produces<PayslipDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        payslips
            .MapPatch("/{payslipId:guid}", Update)
            .WithName("UpdateBudgetPayslip")
            .WithSummary("Renames a payslip. Its owner and its net pay stay.")
            .Produces<PayslipDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        payslips
            .MapDelete("/{payslipId:guid}", Remove)
            .WithName("RemoveBudgetPayslip")
            .WithSummary("Removes a payslip, with its net pay line. Refused while the payslip has other lines, or its net pay has payments or an amount planned in a frozen month.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    private static async Task<IResult> Add(
        int year,
        CreatePayslipRequest request,
        [FromServices] PayslipHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PayslipDto, BudgetError> added = await handlers.AddAsync(year, request, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/payslips/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(added.Error, "The year has no budget", StatusCodes.Status404NotFound),
            PayslipNameTakenError => BudgetEndpoints.Problem(added.Error, "The name is taken", StatusCodes.Status409Conflict),
            PayslipOwnerNotAMemberError or CategoryNotFoundError or CategoryNotLowestLevelError =>
                BudgetEndpoints.Problem(added.Error, "The payslip can't go there", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The payslip can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Get(
        int year,
        Guid payslipId,
        [FromServices] PayslipHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PayslipDto, BudgetError> payslip = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (payslip.IsSuccess)
        {
            return Results.Ok(payslip.Value);
        }

        return payslip.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(payslip.Error, "The year has no budget", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(payslip.Error, "There is no such payslip", StatusCodes.Status404NotFound)
        };
    }

    private static async Task<IResult> Update(
        int year,
        Guid payslipId,
        UpdatePayslipRequest request,
        [FromServices] PayslipHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PayslipDto, BudgetError> updated = await handlers.UpdateAsync(year, payslipId, request, cancellationToken);
        if (updated.IsSuccess)
        {
            return Results.Ok(updated.Value);
        }

        return updated.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(updated.Error, "The year has no budget", StatusCodes.Status404NotFound),
            PayslipNotFoundError => BudgetEndpoints.Problem(updated.Error, "There is no such payslip", StatusCodes.Status404NotFound),
            PayslipNameTakenError => BudgetEndpoints.Problem(updated.Error, "The name is taken", StatusCodes.Status409Conflict),
            _ => BudgetEndpoints.Problem(updated.Error, "The payslip can't be changed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Remove(
        int year,
        Guid payslipId,
        [FromServices] PayslipHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveAsync(year, payslipId, cancellationToken);
        if (removed.IsSuccess)
        {
            return Results.NoContent();
        }

        return removed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            PayslipNotFoundError => BudgetEndpoints.Problem(removed.Error, "There is no such payslip", StatusCodes.Status404NotFound),
            LineInUseError => BudgetEndpoints.Problem(removed.Error, "The payslip's net pay is in use", StatusCodes.Status409Conflict),
            _ => BudgetEndpoints.Problem(removed.Error, "The payslip still has lines", StatusCodes.Status409Conflict)
        };
    }
}

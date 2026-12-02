using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for a budget's proposals: named sets of uncommitted changes. Like the other budget endpoints,
/// they answer 404 while <c>Features:Budget</c> is off.
/// </summary>
public static class BudgetProposalEndpoints
{
    public static IHostApplicationBuilder AddMenloBudgetProposals(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<BudgetProposalHandlers>();
        return builder;
    }

    public static RouteGroupBuilder MapBudgetProposalEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder proposals = api
            .MapGroup("/budgets/{year:int}/proposals")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        proposals.MapGet("/", List)
            .WithName("ListBudgetProposals")
            .WithSummary("Lists a year's proposals by name.")
            .Produces<IReadOnlyList<ProposalDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        proposals.MapPost("/", Create)
            .WithName("CreateBudgetProposal")
            .WithSummary("Creates a proposal with a name. It starts with no changes.")
            .Produces<ProposalDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        proposals.MapPatch("/{proposalId:guid}", Rename)
            .WithName("RenameBudgetProposal")
            .WithSummary("Renames a proposal.")
            .Produces<ProposalDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        proposals.MapDelete("/{proposalId:guid}", Drop)
            .WithName("DropBudgetProposal")
            .WithSummary("Drops a proposal: it is deleted with its changes and the plan stays as it was.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> List(int year, BudgetProposalHandlers handlers, CancellationToken cancellationToken)
    {
        IReadOnlyList<ProposalDto>? proposals = await handlers.ListAsync(year, cancellationToken);

        return proposals is null
            ? BudgetEndpoints.Problem(new BudgetNotFoundError(year), "The year has no budget", StatusCodes.Status404NotFound)
            : Results.Ok(proposals);
    }

    private static async Task<IResult> Create(
        int year,
        CreateProposalRequest request,
        BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<ProposalDto, BudgetError> created = await handlers.CreateAsync(year, request, cancellationToken);
        if (created.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/proposals/{created.Value.Id}", created.Value);
        }

        return created.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(created.Error, "The year has no budget", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(created.Error, "The proposal can't be created", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Rename(
        int year,
        Guid proposalId,
        RenameProposalRequest request,
        BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<ProposalDto, BudgetError> renamed = await handlers.RenameAsync(year, proposalId, request, cancellationToken);
        if (renamed.IsSuccess)
        {
            return Results.Ok(renamed.Value);
        }

        return renamed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(renamed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            ProposalNotFoundError => BudgetEndpoints.Problem(renamed.Error, "The budget has no such proposal", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(renamed.Error, "The proposal can't be renamed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Drop(
        int year,
        Guid proposalId,
        BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> dropped = await handlers.DropAsync(year, proposalId, cancellationToken);

        return dropped.IsSuccess
            ? Results.NoContent()
            : dropped.Error switch
            {
                BudgetNotFoundError => BudgetEndpoints.Problem(dropped.Error, "The year has no budget", StatusCodes.Status404NotFound),
                _ => BudgetEndpoints.Problem(dropped.Error, "The budget has no such proposal", StatusCodes.Status404NotFound)
            };
    }
}

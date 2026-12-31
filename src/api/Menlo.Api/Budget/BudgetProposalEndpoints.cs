using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using Microsoft.AspNetCore.Mvc;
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

        proposals.MapDelete("/{proposalId:guid}", Dismiss)
            .WithName("DismissBudgetProposal")
            .WithSummary("Dismisses a proposal: it is deleted with its changes and the plan stays as it was.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        proposals.MapPost("/{proposalId:guid}/commit", Commit)
            .WithName("CommitBudgetProposal")
            .WithSummary("Commits a proposal: every change in it is applied to the plan from the current month, as one commit, and the proposal is deleted. Answers with the recalculated plan.")
            .Produces<PlanDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        proposals.MapPost("/{proposalId:guid}/changes", Stage)
            .WithName("StageBudgetProposalChange")
            .WithSummary("Stages a change of any kind into a proposal. The plan stays as it was.")
            .Produces<ProposalChangeDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        proposals.MapPatch("/{proposalId:guid}/changes/{changeId:guid}", Edit)
            .WithName("EditBudgetProposalChange")
            .WithSummary("Gives a change staged into a proposal other values. It keeps its kind, line and place, and the plan stays as it was.")
            .Produces<ProposalChangeDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        proposals.MapDelete("/{proposalId:guid}/changes/{changeId:guid}", TakeOut)
            .WithName("TakeOutBudgetProposalChange")
            .WithSummary("Takes a change out of a proposal. Only the change goes; the rest of the proposal and the plan stay.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> List(int year, [FromServices] BudgetProposalHandlers handlers, CancellationToken cancellationToken)
    {
        IReadOnlyList<ProposalDto>? proposals = await handlers.ListAsync(year, cancellationToken);

        return proposals is null
            ? BudgetEndpoints.Problem(new BudgetNotFoundError(year), "The year has no budget", StatusCodes.Status404NotFound)
            : Results.Ok(proposals);
    }

    private static async Task<IResult> Create(
        int year,
        CreateProposalRequest request,
        [FromServices] BudgetProposalHandlers handlers,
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
        [FromServices] BudgetProposalHandlers handlers,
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

    private static async Task<IResult> Dismiss(
        int year,
        Guid proposalId,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> dismissed = await handlers.DismissAsync(year, proposalId, cancellationToken);

        return dismissed.IsSuccess
            ? Results.NoContent()
            : dismissed.Error switch
            {
                BudgetNotFoundError => BudgetEndpoints.Problem(dismissed.Error, "The year has no budget", StatusCodes.Status404NotFound),
                _ => BudgetEndpoints.Problem(dismissed.Error, "The budget has no such proposal", StatusCodes.Status404NotFound)
            };
    }

    private static async Task<IResult> Commit(
        int year,
        Guid proposalId,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PlanDto, BudgetError> committed = await handlers.CommitAsync(year, proposalId, cancellationToken);
        if (committed.IsSuccess)
        {
            return Results.Ok(committed.Value);
        }

        return committed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(committed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            ProposalNotFoundError => BudgetEndpoints.Problem(committed.Error, "The budget has no such proposal", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(committed.Error, "The proposal can't be committed", StatusCodes.Status422UnprocessableEntity)
        };
    }

    private static async Task<IResult> Stage(
        int year,
        Guid proposalId,
        StageProposalChangeRequest request,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<ProposalChangeDto, BudgetError> staged = await handlers.StageAsync(year, proposalId, request, cancellationToken);
        if (staged.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/proposals/{proposalId}/changes/{staged.Value.Id}", staged.Value);
        }

        return ChangeProblem(staged.Error, "The change can't be staged");
    }

    private static async Task<IResult> Edit(
        int year,
        Guid proposalId,
        Guid changeId,
        EditProposalChangeRequest request,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<ProposalChangeDto, BudgetError> edited = await handlers.EditChangeAsync(year, proposalId, changeId, request, cancellationToken);

        return edited.IsSuccess ? Results.Ok(edited.Value) : ChangeProblem(edited.Error, "The change can't be edited");
    }

    // Why a change wasn't staged or edited, which are refused for the same reasons
    private static IResult ChangeProblem(BudgetError error, string title) =>
        error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(error, "The year has no budget", StatusCodes.Status404NotFound),
            ProposalNotFoundError => BudgetEndpoints.Problem(error, "The budget has no such proposal", StatusCodes.Status404NotFound),
            ProposalChangeNotFoundError => BudgetEndpoints.Problem(error, "The proposal has no such change", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(error, "The budget has no such line", StatusCodes.Status404NotFound),
            OverrideNotFoundError or EventAmountNotFoundError or YearlyChangeNotFoundError or SeasonalVariationNotFoundError or ConditionalChangeNotFoundError
                or TriggerEffectNotFoundError =>
                BudgetEndpoints.Problem(error, "The line has no such change", StatusCodes.Status404NotFound),
            PayslipNotFoundError => BudgetEndpoints.Problem(error, "The percentage's base isn't in the budget", StatusCodes.Status404NotFound),
            TriggerNotFoundError => BudgetEndpoints.Problem(error, "The budget has no such trigger", StatusCodes.Status404NotFound),
            EventAmountMonthFrozenError or TriggerMonthFrozenError or OverrideMonthFrozenError or YearlyChangeMonthFrozenError or SeasonalVariationMonthsFrozenError
                or RentalShareNotExpenseError or RentalUnitNotFoundError or EventLineCannotFollowError or NetPayCannotFollowError
                or PercentageCycleError or LineIsCalculatedError or LineIsWorkedOutByHomeLoanError or LineFollowsKnownTaxError or LineFollowsPackageError or InvalidPackageError or NotAnEventLineError or CategoryNotFoundError or CategoryNotLowestLevelError
                or PayerNotAMemberError or BeneficiaryNotAMemberError or BeneficiaryTagNotFoundError =>
                BudgetEndpoints.Problem(error, title, StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(error, title, StatusCodes.Status400BadRequest)
        };

    private static async Task<IResult> TakeOut(
        int year,
        Guid proposalId,
        Guid changeId,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> takenOut = await handlers.TakeOutAsync(year, proposalId, changeId, cancellationToken);
        if (takenOut.IsSuccess)
        {
            return Results.NoContent();
        }

        return takenOut.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(takenOut.Error, "The year has no budget", StatusCodes.Status404NotFound),
            ProposalNotFoundError => BudgetEndpoints.Problem(takenOut.Error, "The budget has no such proposal", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(takenOut.Error, "The proposal has no such change", StatusCodes.Status404NotFound)
        };
    }
}

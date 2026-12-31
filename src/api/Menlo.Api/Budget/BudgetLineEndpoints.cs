using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for a budget's lines, the members who can pay for them and the beneficiary tags that say who
/// they are for. Like the other budget endpoints, they answer 404 while <c>Features:Budget</c> is off.
/// </summary>
public static class BudgetLineEndpoints
{
    public static IHostApplicationBuilder AddMenloBudgetLines(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<BudgetLineHandlers>();
        builder.Services.TryAddScoped<ILineUsage, StoredLineUsage>();
        builder.Services.AddScoped<MemberHandlers>();
        builder.Services.AddScoped<BeneficiaryTagHandlers>();
        return builder;
    }

    public static RouteGroupBuilder MapBudgetLineEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder lines = api
            .MapGroup("/budgets/{year:int}/lines")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        lines.MapPost("/", AddLine)
            .WithName("AddBudgetLine")
            .WithSummary("Adds a line to a lowest-level category of a year's budget, with its payers and beneficiary.")
            .Produces<LineDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        lines.MapGet("/{lineId:guid}", GetLine)
            .WithName("GetBudgetLine")
            .WithSummary("Gets a line of a year's budget, with its payers and beneficiary.")
            .Produces<LineDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        lines.MapPatch("/{lineId:guid}", EditLine)
            .WithName("EditBudgetLine")
            .WithSummary("Changes a line's name, line type, payers, beneficiary or can-be-cut flag, moves it to another lowest-level category, or puts it in a payslip with a payslip kind. Its direction can't change.")
            .Produces<LineDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        lines.MapDelete("/{lineId:guid}", RemoveLine)
            .WithName("RemoveBudgetLine")
            .WithSummary("Removes a line, unless it has payments or an amount planned in a frozen month.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGroup("/members")
            .WithTags("Members")
            .RequireBudgetFeature()
            .MapGet("/", ListMembers)
            .WithName("ListMembers")
            .WithSummary("Lists the household members who have signed in, by name, for choosing who pays for a line.")
            .Produces<IReadOnlyList<MemberDto>>();

        RouteGroupBuilder tags = api
            .MapGroup("/beneficiary-tags")
            .WithTags("Beneficiary tags")
            .RequireBudgetFeature();

        tags.MapGet("/", ListTags)
            .WithName("ListBeneficiaryTags")
            .WithSummary("Lists the beneficiary tags, by name.")
            .Produces<IReadOnlyList<BeneficiaryTagDto>>();

        tags.MapPost("/", CreateTag)
            .WithName("CreateBeneficiaryTag")
            .WithSummary("Creates a beneficiary tag: a named stand-in for someone who doesn't sign in.")
            .Produces<BeneficiaryTagDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tags.MapGet("/{id:guid}", GetTag)
            .WithName("GetBeneficiaryTag")
            .WithSummary("Gets a beneficiary tag.")
            .Produces<BeneficiaryTagDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        tags.MapPatch("/{id:guid}", RenameTag)
            .WithName("RenameBeneficiaryTag")
            .WithSummary("Renames a beneficiary tag. It keeps its identity, so every line that uses it follows.")
            .Produces<BeneficiaryTagDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    private static async Task<IResult> AddLine(
        int year,
        AddLineRequest request,
        [FromServices] BudgetLineHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<LineDto, BudgetError> added = await handlers.AddLineAsync(year, request, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/lines/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(added.Error, "The year has no budget", StatusCodes.Status404NotFound),
            CategoryNotFoundError or CategoryNotLowestLevelError or PayerNotAMemberError
                or BeneficiaryNotAMemberError or BeneficiaryTagNotFoundError or RentalUnitNotFoundError
                or UtilityRecoveryNotIncomeError or PayslipNotFoundError =>
                BudgetEndpoints.Problem(added.Error, "The line can't go there", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The line can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> GetLine(
        int year,
        Guid lineId,
        [FromServices] BudgetLineHandlers handlers,
        CancellationToken cancellationToken) =>
        await handlers.GetLineAsync(year, lineId, cancellationToken) is { } line
            ? Results.Ok(line)
            : BudgetEndpoints.Problem(
                new LineNotFoundError(new LineId(lineId)),
                "The budget has no such line",
                StatusCodes.Status404NotFound);

    private static async Task<IResult> EditLine(
        int year,
        Guid lineId,
        EditLineRequest request,
        [FromServices] BudgetLineHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<LineDto, BudgetError> edited = await handlers.EditLineAsync(year, lineId, request, cancellationToken);
        if (edited.IsSuccess)
        {
            return Results.Ok(edited.Value);
        }

        return edited.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(edited.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(edited.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            PayslipNotFoundError missing when missing.PayslipId.Value == request.Percentage?.BasePayslipId =>
                BudgetEndpoints.Problem(edited.Error, "The percentage's base isn't in the budget", StatusCodes.Status404NotFound),
            CategoryNotFoundError or CategoryNotLowestLevelError or PayerNotAMemberError
                or BeneficiaryNotAMemberError or BeneficiaryTagNotFoundError or PayslipNotFoundError
                or PayslipLineHasPaymentsError or PayslipLineHasRentalUnitError or PayslipLineCannotMoveError
                or EventLineCannotFollowError or NetPayCannotFollowError or PercentageCycleError or LineIsWorkedOutByHomeLoanError or LineFollowsKnownTaxError or LineFollowsPackageError =>
                BudgetEndpoints.Problem(edited.Error, "The line can't go there", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(edited.Error, "The line can't be changed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> RemoveLine(
        int year,
        Guid lineId,
        [FromServices] BudgetLineHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveLineAsync(year, lineId, cancellationToken);
        if (removed.IsSuccess)
        {
            return Results.NoContent();
        }

        return removed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(removed.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            LineHasFollowersError => BudgetEndpoints.Problem(removed.Error, "Other lines follow the line", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(removed.Error, "The line can't be removed", StatusCodes.Status409Conflict)
        };
    }

    private static async Task<IResult> ListMembers([FromServices] MemberHandlers handlers, CancellationToken cancellationToken) =>
        Results.Ok(await handlers.ListAsync(cancellationToken));

    private static async Task<IResult> ListTags([FromServices] BeneficiaryTagHandlers handlers, CancellationToken cancellationToken) =>
        Results.Ok(await handlers.ListAsync(cancellationToken));

    private static async Task<IResult> GetTag(
        Guid id,
        [FromServices] BeneficiaryTagHandlers handlers,
        CancellationToken cancellationToken) =>
        await handlers.GetAsync(id, cancellationToken) is { } tag
            ? Results.Ok(tag)
            : TagProblem(new BeneficiaryTagNotFoundError(new BeneficiaryTagId(id)));

    private static async Task<IResult> CreateTag(
        BeneficiaryTagRequest request,
        [FromServices] BeneficiaryTagHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<BeneficiaryTagDto, BudgetError> created = await handlers.CreateAsync(request.Name, cancellationToken);
        if (created.IsSuccess)
        {
            return Results.Created($"/api/beneficiary-tags/{created.Value.Id}", created.Value);
        }

        return TagProblem(created.Error);
    }

    private static async Task<IResult> RenameTag(
        Guid id,
        BeneficiaryTagRequest request,
        [FromServices] BeneficiaryTagHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<BeneficiaryTagDto, BudgetError> renamed = await handlers.RenameAsync(id, request.Name, cancellationToken);

        return renamed.IsSuccess ? Results.Ok(renamed.Value) : TagProblem(renamed.Error);
    }

    private static IResult TagProblem(BudgetError error) => error switch
    {
        BeneficiaryTagNotFoundError => BudgetEndpoints.Problem(error, "There is no such beneficiary tag", StatusCodes.Status404NotFound),
        BeneficiaryTagNameTakenError => BudgetEndpoints.Problem(error, "The name is taken", StatusCodes.Status409Conflict),
        _ => BudgetEndpoints.Problem(error, "The beneficiary tag can't be saved", StatusCodes.Status400BadRequest)
    };
}

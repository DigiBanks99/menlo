using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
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
        builder.Services.AddScoped<MemberHandlers>();
        builder.Services.AddScoped<BeneficiaryTagHandlers>();
        return builder;
    }

    public static RouteGroupBuilder MapBudgetLineEndpoints(this RouteGroupBuilder api)
    {
        api.MapGroup("/budgets/{year:int}/lines")
            .WithTags("Budgets")
            .RequireBudgetFeature()
            .MapPost("/", AddLine)
            .WithName("AddBudgetLine")
            .WithSummary("Adds a line to a lowest-level category of a year's budget, with its payers and beneficiary.")
            .Produces<LineDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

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
        BudgetLineHandlers handlers,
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
                or UtilityRecoveryNotIncomeError =>
                BudgetEndpoints.Problem(added.Error, "The line can't go there", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The line can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> ListMembers(MemberHandlers handlers, CancellationToken cancellationToken) =>
        Results.Ok(await handlers.ListAsync(cancellationToken));

    private static async Task<IResult> ListTags(BeneficiaryTagHandlers handlers, CancellationToken cancellationToken) =>
        Results.Ok(await handlers.ListAsync(cancellationToken));

    private static async Task<IResult> CreateTag(
        BeneficiaryTagRequest request,
        BeneficiaryTagHandlers handlers,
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
        BeneficiaryTagHandlers handlers,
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

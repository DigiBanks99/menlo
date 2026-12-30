using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.Abstractions;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for the household's budgets, one per calendar year. They answer 404 while
/// <c>Features:Budget</c> is off, and every signed-in member may use them.
/// </summary>
public static class BudgetEndpoints
{
    public static IHostApplicationBuilder AddMenloBudget(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<BudgetHandlers>();
        builder.AddMenloBudgetLines();
        builder.AddMenloBudgetPlan();
        builder.AddMenloBudgetTriggers();
        builder.AddMenloBudgetProposals();
        builder.AddMenloBudgetAgent();
        builder.AddMenloPayslips();
        builder.AddMenloPayments();
        builder.AddMenloBudgetViews();
        return builder;
    }

    public static RouteGroupBuilder MapBudgetEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder budgets = api
            .MapGroup("/budgets")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        budgets
            .MapPost("/", Create)
            .WithName("CreateBudget")
            .WithSummary("Creates the budget for a calendar year. A year has one budget.")
            .Produces<BudgetDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        budgets
            .MapGet("/{year:int}", Get)
            .WithName("GetBudget")
            .WithSummary("Gets the budget for a calendar year, with its category tree.")
            .Produces<BudgetDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets
            .MapGet("/{year:int}/categories/{categoryId:guid}", GetCategory)
            .WithName("GetBudgetCategory")
            .WithSummary("Gets a category of a year's budget, with its subcategories.")
            .Produces<CategoryDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets
            .MapDelete("/{year:int}", Delete)
            .WithName("DeleteBudget")
            .WithSummary("Deletes a year's budget as a whole, with its categories, lines, payslips, triggers and proposals. Beneficiary tags and rental units stay. Refused when a line has a payment, or when the year has started.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets
            .MapPost("/{year:int}/copy", CopyToNextYear)
            .WithName("CopyBudgetToNextYear")
            .WithSummary("Copies a year's budget to next year: its categories and lines, each line's baseline from December, and all twelve months planned. A trigger that has happened folds into the baseline; one still expected carries. The lines that follow inflation go up by the inflation that counts on 1 January. Overrides and actuals stay behind.")
            .Produces<BudgetDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        budgets
            .MapGet("/{year:int}/copy-checklist", GetCopyChecklist)
            .WithName("GetBudgetCopyChecklist")
            .WithSummary("Reads what copying a year to next year asks about: the triggers, the event lines, the lines planned at R0 all year, and the lines that can follow inflation, with the inflation that counts on 1 January.")
            .Produces<CopyChecklistDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets
            .MapPost("/{year:int}/categories", AddCategory)
            .WithName("AddBudgetCategory")
            .WithSummary("Adds a category to a year's budget, at the top level or under a top-level category. Categories nest at most two deep.")
            .Produces<CategoryDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets
            .MapPatch("/{year:int}/categories/{categoryId:guid}", UpdateCategory)
            .WithName("UpdateBudgetCategory")
            .WithSummary("Renames a category, moves it under a top-level category or to the top level, or both. The category keeps its ID.")
            .Produces<CategoryDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets
            .MapDelete("/{year:int}/categories/{categoryId:guid}", RemoveCategory)
            .WithName("RemoveBudgetCategory")
            .WithSummary("Removes a category from a year's budget, for good. Only an empty category can be removed.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapBudgetLineEndpoints();
        api.MapBudgetPlanEndpoints();
        api.MapBudgetTriggerEndpoints();
        api.MapBudgetProposalEndpoints();
        api.MapBudgetAgentEndpoints();
        api.MapPayslipEndpoints();
        api.MapPaymentEndpoints();
        api.MapBudgetViewEndpoints();

        return api;
    }

    private static async Task<IResult> Create(
        CreateBudgetRequest request,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<BudgetDto, BudgetError> created = await handlers.CreateAsync(request.Year, cancellationToken);
        if (created.IsSuccess)
        {
            return Results.Created($"/api/budgets/{created.Value.Year}", created.Value);
        }

        return created.Error is BudgetYearTakenError
            ? Problem(created.Error, "The year already has a budget", StatusCodes.Status409Conflict)
            : Problem(created.Error, "The budget can't be created", StatusCodes.Status400BadRequest);
    }

    private static async Task<IResult> Delete(int year, [FromServices] BudgetHandlers handlers, CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> deleted = await handlers.DeleteAsync(year, cancellationToken);
        if (deleted.IsSuccess)
        {
            return Results.NoContent();
        }

        return deleted.Error switch
        {
            BudgetNotFoundError => Problem(deleted.Error, "The year has no budget", StatusCodes.Status404NotFound),
            BudgetHasPaymentsError => Problem(deleted.Error, "The budget has payments", StatusCodes.Status409Conflict),
            BudgetYearStartedError => Problem(deleted.Error, "The year has started", StatusCodes.Status422UnprocessableEntity),
            _ => Problem(deleted.Error, "The budget can't be deleted", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Get(int year, [FromServices] BudgetHandlers handlers, CancellationToken cancellationToken) =>
        await handlers.GetAsync(year, cancellationToken) is { } budget
            ? Results.Ok(budget)
            : Problem(new BudgetNotFoundError(year), "The year has no budget", StatusCodes.Status404NotFound);

    private static async Task<IResult> GetCategory(
        int year,
        Guid categoryId,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<CategoryDto, BudgetError> category = await handlers.GetCategoryAsync(year, categoryId, cancellationToken);
        if (category.IsSuccess)
        {
            return Results.Ok(category.Value);
        }

        return category.Error switch
        {
            BudgetNotFoundError => Problem(category.Error, "The year has no budget", StatusCodes.Status404NotFound),
            _ => Problem(category.Error, "The year has no such category", StatusCodes.Status404NotFound)
        };
    }

    private static async Task<IResult> GetCopyChecklist(int year, [FromServices] BudgetHandlers handlers, CancellationToken cancellationToken) =>
        await handlers.GetCopyChecklistAsync(year, cancellationToken) is { } checklist
            ? Results.Ok(checklist)
            : Problem(new BudgetNotFoundError(year), "The year has no budget", StatusCodes.Status404NotFound);

    private static async Task<IResult> CopyToNextYear(
        int year,
        HttpRequest httpRequest,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        // The checklist's answers are optional: a copy with no body takes what the budget records
        CopyBudgetRequest? request = httpRequest.HasJsonContentType() && httpRequest.ContentLength != 0
            ? await httpRequest.ReadFromJsonAsync<CopyBudgetRequest>(cancellationToken)
            : null;
        Result<BudgetDto, BudgetError> copied = await handlers.CopyToNextYearAsync(year, request, cancellationToken);
        if (copied.IsSuccess)
        {
            return Results.Created($"/api/budgets/{copied.Value.Year}", copied.Value);
        }

        return copied.Error switch
        {
            BudgetNotFoundError => Problem(copied.Error, "The year has no budget", StatusCodes.Status404NotFound),
            BudgetYearTakenError => Problem(copied.Error, "Next year already has a budget", StatusCodes.Status409Conflict),
            TriggerNotFoundError => Problem(copied.Error, "The budget has no such trigger", StatusCodes.Status404NotFound),
            LineNotFoundError => Problem(copied.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            _ => Problem(copied.Error, "The budget can't be copied", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> AddCategory(
        int year,
        AddCategoryRequest request,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<CategoryDto, BudgetError> added = await handlers.AddCategoryAsync(year, request.Name, request.ParentId, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/categories/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError => Problem(added.Error, "The year has no budget", StatusCodes.Status404NotFound),
            CategoryNameTakenError => Problem(added.Error, "The name is taken", StatusCodes.Status409Conflict),
            CategoryTooDeepError or CategoryNotFoundError or CategoryHasLinesError =>
                Problem(added.Error, "The category can't go there", StatusCodes.Status422UnprocessableEntity),
            _ => Problem(added.Error, "The category can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> UpdateCategory(
        int year,
        Guid categoryId,
        UpdateCategoryRequest request,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<CategoryDto, BudgetError> updated = await handlers.UpdateCategoryAsync(
            year, categoryId, request.Name, request.HasParentId, request.ParentId, cancellationToken);
        if (updated.IsSuccess)
        {
            return Results.Ok(updated.Value);
        }

        return updated.Error switch
        {
            BudgetNotFoundError => Problem(updated.Error, "The year has no budget", StatusCodes.Status404NotFound),
            CategoryNotFoundError { CategoryId.Value: var missing } when missing == categoryId =>
                Problem(updated.Error, "The budget has no such category", StatusCodes.Status404NotFound),
            CategoryNameTakenError => Problem(updated.Error, "The name is taken", StatusCodes.Status409Conflict),
            CategoryTooDeepError or CategoryNotFoundError or CategoryOwnParentError or CategoryHasChildrenError
                or CategoryHasLinesError =>
                Problem(updated.Error, "The category can't go there", StatusCodes.Status422UnprocessableEntity),
            _ => Problem(updated.Error, "The category can't be changed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> RemoveCategory(
        int year,
        Guid categoryId,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveCategoryAsync(year, categoryId, cancellationToken);
        if (removed.IsSuccess)
        {
            return Results.NoContent();
        }

        return removed.Error switch
        {
            BudgetNotFoundError => Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            CategoryNotFoundError => Problem(removed.Error, "The year has no such category", StatusCodes.Status404NotFound),
            CategoryNotEmptyError => Problem(removed.Error, "The category isn't empty", StatusCodes.Status409Conflict),
            CategoryHasUnsortedSplitsError => Problem(removed.Error, "The category has unsorted splits", StatusCodes.Status409Conflict),
            _ => Problem(removed.Error, "The category can't be removed", StatusCodes.Status400BadRequest)
        };
    }

    internal static IResult Problem(Error error, string title, int statusCode) =>
        Results.Problem(
            title: title,
            detail: error.Message,
            statusCode: statusCode,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
}

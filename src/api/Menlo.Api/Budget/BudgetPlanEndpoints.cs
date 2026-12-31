using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for a budget's plan: committing monthly amounts to its lines, overriding one month of a line or
/// removing that override, adding and removing a line's yearly changes and seasonal variations, giving an event line amounts in chosen months, and reading what they
/// plan. Like the other budget endpoints, they answer 404 while <c>Features:Budget</c> is off.
/// </summary>
public static class BudgetPlanEndpoints
{
    public static IHostApplicationBuilder AddMenloBudgetPlan(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<BudgetPlanHandlers>();
        builder.Services.AddScoped<BudgetHomeLoanHandlers>();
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

        budgets.MapDelete("/lines/{lineId:guid}/overrides/{month:int}", RemoveOverride)
            .WithName("RemoveBudgetLineOverride")
            .WithSummary("Removes the override on one month of a line, the current month or later, so the month plans its calculated amount again.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapPost("/lines/{lineId:guid}/yearly-changes", AddYearlyChange)
            .WithName("AddBudgetLineYearlyChange")
            .WithSummary("Raises or lowers a line's baseline from a month onwards, by a percentage or an amount, and keeps the rate so year copy can plan it again.")
            .Produces<YearlyChangeDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapDelete("/lines/{lineId:guid}/yearly-changes/{changeId:guid}", RemoveYearlyChange)
            .WithName("RemoveBudgetLineYearlyChange")
            .WithSummary("Removes a yearly change and recalculates the line from the current month only.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets.MapPost("/lines/{lineId:guid}/payers", ChangePayers)
            .WithName("ChangeBudgetLinePayers")
            .WithSummary("Changes who pays for a line from a month onwards. Earlier months keep who paid then.")
            .Produces<PayersChangeDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapPost("/lines/{lineId:guid}/rental-shares", SetRentalShare)
            .WithName("SetBudgetLineRentalShare")
            .WithSummary("Sets the share of an expense line that a rental unit carries, from a month onwards. A share of 0 ends it.")
            .Produces<RentalShareDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapPost("/lines/{lineId:guid}/triggered-payers", AddTriggeredPayers)
            .WithName("AddBudgetLineTriggeredPayers")
            .WithSummary("Adds a who-pays split that starts in a trigger's month and moves with the trigger. Months before the current one keep who paid.")
            .Produces<TriggeredPayersDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapDelete("/lines/{lineId:guid}/triggered-payers/{effectId:guid}", RemoveTriggeredPayers)
            .WithName("RemoveBudgetLineTriggeredPayers")
            .WithSummary("Removes a triggered who-pays change. Months before the current one keep who paid.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets.MapPost("/lines/{lineId:guid}/triggered-rental-shares", AddTriggeredRentalShare)
            .WithName("AddBudgetLineTriggeredRentalShare")
            .WithSummary("Adds a rental unit's share of an expense line that starts in a trigger's month and moves with the trigger.")
            .Produces<TriggeredRentalShareDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapDelete("/lines/{lineId:guid}/triggered-rental-shares/{effectId:guid}", RemoveTriggeredRentalShare)
            .WithName("RemoveBudgetLineTriggeredRentalShare")
            .WithSummary("Removes a triggered rental share. Months before the current one keep each unit's share.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets.MapPut("/lines/{lineId:guid}/event-amounts/{month:int}", SetEventAmount)
            .WithName("SetBudgetLineEventAmount")
            .WithSummary("Gives an event line an amount in one month, the current month or later. Months without an amount plan R0.")
            .Produces<EventAmountDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapDelete("/lines/{lineId:guid}/event-amounts/{month:int}", RemoveEventAmount)
            .WithName("RemoveBudgetLineEventAmount")
            .WithSummary("Removes an event line's amount in one month, the current month or later, so the month plans R0 again.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapPost("/lines/{lineId:guid}/conditional-changes", AddConditionalChange)
            .WithName("AddBudgetLineConditionalChange")
            .WithSummary("Raises or lowers a line's amount from a trigger's month onwards, by a percentage or an amount. The change moves when the trigger moves.")
            .Produces<ConditionalChangeDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets.MapDelete("/lines/{lineId:guid}/conditional-changes/{changeId:guid}", RemoveConditionalChange)
            .WithName("RemoveBudgetLineConditionalChange")
            .WithSummary("Removes a conditional change and recalculates the line from the current month only.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets.MapPost("/lines/{lineId:guid}/seasonal-variations", AddSeasonalVariation)
            .WithName("AddBudgetLineSeasonalVariation")
            .WithSummary("Raises or lowers a line's amount in chosen months only, by a percentage or an amount, and keeps the rate so year copy can carry it.")
            .Produces<SeasonalVariationDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        budgets.MapDelete("/lines/{lineId:guid}/seasonal-variations/{variationId:guid}", RemoveSeasonalVariation)
            .WithName("RemoveBudgetLineSeasonalVariation")
            .WithSummary("Removes a seasonal variation and recalculates the line from the current month only.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets.MapGet("/plan", GetPlan)
            .WithName("GetBudgetPlan")
            .WithSummary("Gets a year's categories, their lines and each line's planned amount for each month, with each category's set-up state. With proposals=id,id it previews those proposals switched on, in that order, for open months, without storing anything; one that changes the same line in a month as one before it is reported as blocked rather than applied.")
            .Produces<PlanDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets.MapGet("/months/{month:int}", GetMonth)
            .WithName("GetBudgetMonth")
            .WithSummary("Gets a month as a table: each line's planned and actual amounts, variance, year to date, judgement band and short text, grouped by line type, then each category and the net. Judgements are worked out on every read, because they depend on the current month.")
            .Produces<MonthTableDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> Commit(
        int year,
        CommitRequest request,
        [FromServices] BudgetPlanHandlers handlers,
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
            CommitMonthFrozenError or LineNotFoundError or LineIsCalculatedError or LineIsWorkedOutByHomeLoanError or LineFollowsKnownTaxError or LineFollowsPackageError =>
                BudgetEndpoints.Problem(committed.Error, "The amounts can't be committed", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(committed.Error, "The amounts can't be committed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> Override(
        int year,
        Guid lineId,
        int month,
        OverrideRequest request,
        [FromServices] BudgetPlanHandlers handlers,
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

    private static async Task<IResult> RemoveOverride(
        int year,
        Guid lineId,
        int month,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveOverrideAsync(year, lineId, month, cancellationToken);
        if (removed.IsSuccess)
        {
            return Results.NoContent();
        }

        return removed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(removed.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            OverrideNotFoundError => BudgetEndpoints.Problem(removed.Error, "The month has no override", StatusCodes.Status404NotFound),
            OverrideMonthFrozenError =>
                BudgetEndpoints.Problem(removed.Error, "The override can't be removed", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(removed.Error, "The override can't be removed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> AddYearlyChange(
        int year,
        Guid lineId,
        YearlyChangeRequest request,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<YearlyChangeDto, BudgetError> added = await handlers.AddYearlyChangeAsync(year, lineId, request, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/lines/{lineId}/yearly-changes/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(added.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(added.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            YearlyChangeMonthFrozenError or LineIsCalculatedError or LineIsWorkedOutByHomeLoanError or LineFollowsKnownTaxError or LineFollowsPackageError =>
                BudgetEndpoints.Problem(added.Error, "The yearly change can't be added", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The yearly change can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> ChangePayers(
        int year,
        Guid lineId,
        PayersChangeRequest request,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PayersChangeDto, BudgetError> changed = await handlers.ChangePayersAsync(year, lineId, request, cancellationToken);
        if (changed.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/lines/{lineId}/payers", changed.Value);
        }

        return changed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(changed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(changed.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            PayerChangeMonthFrozenError or PayerNotAMemberError =>
                BudgetEndpoints.Problem(changed.Error, "Who pays can't be changed", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(changed.Error, "Who pays can't be changed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> SetRentalShare(
        int year,
        Guid lineId,
        RentalShareRequest request,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<RentalShareDto, BudgetError> set = await handlers.SetRentalShareAsync(year, lineId, request, cancellationToken);
        if (set.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/lines/{lineId}/rental-shares", set.Value);
        }

        return set.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(set.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(set.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            RentalShareMonthFrozenError or RentalShareNotExpenseError or RentalUnitNotFoundError =>
                BudgetEndpoints.Problem(set.Error, "The rental share can't be set", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(set.Error, "The rental share can't be set", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> AddTriggeredPayers(
        int year,
        Guid lineId,
        TriggeredPayersRequest request,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<TriggeredPayersDto, BudgetError> added = await handlers.AddTriggeredPayersAsync(year, lineId, request, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/lines/{lineId}/triggered-payers/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError or LineNotFoundError or TriggerNotFoundError => NotFound(added.Error),
            PayerNotAMemberError =>
                BudgetEndpoints.Problem(added.Error, "The triggered who-pays change can't be added", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The triggered who-pays change can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> RemoveTriggeredPayers(
        int year,
        Guid lineId,
        Guid effectId,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveTriggeredPayersAsync(year, lineId, effectId, cancellationToken);
        return removed.IsSuccess ? Results.NoContent() : NotFound(removed.Error);
    }

    private static async Task<IResult> AddTriggeredRentalShare(
        int year,
        Guid lineId,
        TriggeredRentalShareRequest request,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<TriggeredRentalShareDto, BudgetError> added = await handlers.AddTriggeredRentalShareAsync(year, lineId, request, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/lines/{lineId}/triggered-rental-shares/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError or LineNotFoundError or TriggerNotFoundError => NotFound(added.Error),
            RentalShareNotExpenseError or RentalUnitNotFoundError =>
                BudgetEndpoints.Problem(added.Error, "The triggered rental share can't be added", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The triggered rental share can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> RemoveTriggeredRentalShare(
        int year,
        Guid lineId,
        Guid effectId,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveTriggeredRentalShareAsync(year, lineId, effectId, cancellationToken);
        return removed.IsSuccess ? Results.NoContent() : NotFound(removed.Error);
    }

    // The year, line, trigger or effect a request names isn't there
    private static IResult NotFound(BudgetError error) => error switch
    {
        BudgetNotFoundError => BudgetEndpoints.Problem(error, "The year has no budget", StatusCodes.Status404NotFound),
        LineNotFoundError => BudgetEndpoints.Problem(error, "The budget has no such line", StatusCodes.Status404NotFound),
        TriggerNotFoundError => BudgetEndpoints.Problem(error, "The budget has no such trigger", StatusCodes.Status404NotFound),
        _ => BudgetEndpoints.Problem(error, "The line has no such trigger effect", StatusCodes.Status404NotFound)
    };

    private static async Task<IResult> RemoveYearlyChange(
        int year,
        Guid lineId,
        Guid changeId,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveYearlyChangeAsync(year, lineId, changeId, cancellationToken);
        if (removed.IsSuccess)
        {
            return Results.NoContent();
        }

        return removed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(removed.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(removed.Error, "The line has no such yearly change", StatusCodes.Status404NotFound)
        };
    }

    private static async Task<IResult> SetEventAmount(
        int year,
        Guid lineId,
        int month,
        EventAmountRequest request,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<EventAmountDto, BudgetError> set = await handlers.SetEventAmountAsync(year, lineId, month, request, cancellationToken);
        if (set.IsSuccess)
        {
            return Results.Ok(set.Value);
        }

        return set.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(set.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(set.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            EventAmountMonthFrozenError or NotAnEventLineError =>
                BudgetEndpoints.Problem(set.Error, "The event amount can't be set", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(set.Error, "The event amount can't be set", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> RemoveEventAmount(
        int year,
        Guid lineId,
        int month,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveEventAmountAsync(year, lineId, month, cancellationToken);
        if (removed.IsSuccess)
        {
            return Results.NoContent();
        }

        return removed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(removed.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            EventAmountNotFoundError => BudgetEndpoints.Problem(removed.Error, "The month has no event amount", StatusCodes.Status404NotFound),
            EventAmountMonthFrozenError or NotAnEventLineError =>
                BudgetEndpoints.Problem(removed.Error, "The event amount can't be removed", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(removed.Error, "The event amount can't be removed", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> AddConditionalChange(
        int year,
        Guid lineId,
        ConditionalChangeRequest request,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<ConditionalChangeDto, BudgetError> added = await handlers.AddConditionalChangeAsync(year, lineId, request, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/lines/{lineId}/conditional-changes/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(added.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(added.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            TriggerNotFoundError => BudgetEndpoints.Problem(added.Error, "The budget has no such trigger", StatusCodes.Status404NotFound),
            LineIsCalculatedError or LineIsWorkedOutByHomeLoanError or LineFollowsKnownTaxError or LineFollowsPackageError =>
                BudgetEndpoints.Problem(added.Error, "The conditional change can't be added", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The conditional change can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> RemoveConditionalChange(
        int year,
        Guid lineId,
        Guid changeId,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveConditionalChangeAsync(year, lineId, changeId, cancellationToken);
        if (removed.IsSuccess)
        {
            return Results.NoContent();
        }

        return removed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(removed.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(removed.Error, "The line has no such conditional change", StatusCodes.Status404NotFound)
        };
    }

    private static async Task<IResult> AddSeasonalVariation(
        int year,
        Guid lineId,
        SeasonalVariationRequest request,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<SeasonalVariationDto, BudgetError> added = await handlers.AddSeasonalVariationAsync(year, lineId, request, cancellationToken);
        if (added.IsSuccess)
        {
            return Results.Created($"/api/budgets/{year}/lines/{lineId}/seasonal-variations/{added.Value.Id}", added.Value);
        }

        return added.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(added.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(added.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            SeasonalVariationMonthsFrozenError or LineIsCalculatedError or LineIsWorkedOutByHomeLoanError or LineFollowsKnownTaxError or LineFollowsPackageError =>
                BudgetEndpoints.Problem(added.Error, "The seasonal variation can't be added", StatusCodes.Status422UnprocessableEntity),
            _ => BudgetEndpoints.Problem(added.Error, "The seasonal variation can't be added", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> RemoveSeasonalVariation(
        int year,
        Guid lineId,
        Guid variationId,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveSeasonalVariationAsync(year, lineId, variationId, cancellationToken);
        if (removed.IsSuccess)
        {
            return Results.NoContent();
        }

        return removed.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(removed.Error, "The year has no budget", StatusCodes.Status404NotFound),
            LineNotFoundError => BudgetEndpoints.Problem(removed.Error, "The budget has no such line", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(removed.Error, "The line has no such seasonal variation", StatusCodes.Status404NotFound)
        };
    }

    private static async Task<IResult> GetMonth(
        int year,
        int month,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<MonthTableDto, BudgetError> table = await handlers.GetMonthAsync(year, month, cancellationToken);
        if (table.IsSuccess)
        {
            return Results.Ok(table.Value);
        }

        return table.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(table.Error, "The year has no budget", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(table.Error, "The month can't be read", StatusCodes.Status400BadRequest)
        };
    }

    private static async Task<IResult> GetPlan(
        int year,
        string? proposals,
        [FromServices] BudgetPlanHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<Guid>, BudgetError> ids = ParseProposalIds(proposals);
        if (ids.IsFailure)
        {
            return BudgetEndpoints.Problem(ids.Error, "The proposals can't be switched on", StatusCodes.Status400BadRequest);
        }

        Result<PlanDto, BudgetError> plan = await handlers.GetAsync(year, ids.Value, cancellationToken);
        if (plan.IsSuccess)
        {
            return Results.Ok(plan.Value);
        }

        return plan.Error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(plan.Error, "The year has no budget", StatusCodes.Status404NotFound),
            _ => BudgetEndpoints.Problem(plan.Error, "The budget has no such proposal", StatusCodes.Status404NotFound)
        };
    }

    /// <summary>
    /// Reads the proposals to switch on from <c>proposals=id,id</c>, in order. Blank parts are skipped, so an empty
    /// list switches none on.
    /// </summary>
    internal static Result<IReadOnlyList<Guid>, BudgetError> ParseProposalIds(string? proposals)
    {
        List<Guid> ids = [];
        foreach (string part in (proposals ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Guid.TryParse(part, out Guid id))
            {
                return new InvalidProposalIdError(part);
            }

            ids.Add(id);
        }

        return ids;
    }
}

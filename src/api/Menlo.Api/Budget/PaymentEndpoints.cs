using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.Abstractions;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for a budget's payments. Like the other budget endpoints, they answer 404 while
/// <c>Features:Budget</c> is off, and every signed-in member may use them.
/// </summary>
public static class PaymentEndpoints
{
    public static IHostApplicationBuilder AddMenloPayments(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<PaymentHandlers>();
        builder.Services.AddScoped<Menlo.Api.Ui.Budgets.BudgetPaymentsLoader>();
        return builder;
    }

    public static RouteGroupBuilder MapPaymentEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder budgets = api
            .MapGroup("/budgets/{year:int}")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        budgets
            .MapPost("/payments", Record)
            .WithName("RecordBudgetPayment")
            .WithSummary("Records a payment on a year's budget: one or more splits, each on a line or unsorted on a lowest-level category.")
            .Produces<PaymentDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets
            .MapPost("/lines/{lineId:guid}/months/{month:int}/nothing-this-month", NothingThisMonth)
            .WithName("RecordBudgetNothingThisMonth")
            .WithSummary("Records that nothing was paid on a line in a month, as the signed-in member, so the line's plan no longer stands in.")
            .Produces<PaymentDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        budgets
            .MapGet("/lines/{lineId:guid}/months/{month:int}/payments", ListForLine)
            .WithName("ListBudgetLineMonthPayments")
            .WithSummary("Lists the payments with a split on a line in a month, oldest first.")
            .Produces<IReadOnlyList<MonthPaymentDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets
            .MapGet("/categories/{categoryId:guid}/months/{month:int}/payments", ListForCategory)
            .WithName("ListBudgetCategoryMonthPayments")
            .WithSummary("Lists the payments with a split on a category's lines, or unsorted on the category, in a month, oldest first.")
            .Produces<IReadOnlyList<MonthPaymentDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        budgets
            .MapGet("/payments/defaults", Defaults)
            .WithName("GetBudgetPaymentDefaults")
            .WithSummary("Works out the member to fill in for a payment, and the line matched from its note.")
            .Produces<PaymentDefaultsDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> Record(
        int year,
        RecordPaymentRequest request,
        PaymentHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PaymentDto, Error> recorded = await handlers.RecordAsync(year, request, cancellationToken);

        return recorded.IsSuccess
            ? Results.Created($"/api/budgets/{year}/payments/{recorded.Value.Id}", recorded.Value)
            : Problem(recorded.Error, "The payment can't be recorded", missingIsNotFound: false);
    }

    private static async Task<IResult> NothingThisMonth(
        int year,
        Guid lineId,
        int month,
        PaymentHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PaymentDto, Error> recorded = await handlers.RecordNothingThisMonthAsync(year, lineId, month, cancellationToken);

        return recorded.IsSuccess
            ? Results.Created($"/api/budgets/{year}/payments/{recorded.Value.Id}", recorded.Value)
            : Problem(recorded.Error, "Nothing this month can't be recorded");
    }

    private static async Task<IResult> ListForLine(
        int year,
        Guid lineId,
        int month,
        PaymentHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<MonthPaymentDto>, Error> payments = await handlers.ListForLineAsync(year, lineId, month, cancellationToken);

        return payments.IsSuccess ? Results.Ok(payments.Value) : Problem(payments.Error, "The payments can't be read");
    }

    private static async Task<IResult> ListForCategory(
        int year,
        Guid categoryId,
        int month,
        PaymentHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<MonthPaymentDto>, Error> payments = await handlers.ListForCategoryAsync(year, categoryId, month, cancellationToken);

        return payments.IsSuccess ? Results.Ok(payments.Value) : Problem(payments.Error, "The payments can't be read");
    }

    private static async Task<IResult> Defaults(
        int year,
        PaymentHandlers handlers,
        CancellationToken cancellationToken,
        PaymentKind? kind = null,
        [FromQuery] Guid[]? lines = null,
        [FromQuery] Guid[]? categories = null,
        string? note = null)
    {
        Result<PaymentDefaultsDto, Error> defaults = await handlers.DefaultsAsync(
            year, kind, lines ?? [], categories ?? [], note, cancellationToken);

        return defaults.IsSuccess ? Results.Ok(defaults.Value) : Problem(defaults.Error, "The defaults can't be worked out");
    }

    // A line or category missing from the year is a 404 where the route names it, and a broken rule of the payment where
    // the body does
    private static IResult Problem(Error error, string title, bool missingIsNotFound = true) =>
        error switch
        {
            BudgetNotFoundError => BudgetEndpoints.Problem(error, "The year has no budget", StatusCodes.Status404NotFound),
            PaymentLineNotFoundError or PaymentCategoryNotFoundError when missingIsNotFound =>
                BudgetEndpoints.Problem(error, "Not found in the year's budget", StatusCodes.Status404NotFound),
            NothingThisMonthNotAllowedError => BudgetEndpoints.Problem(error, title, StatusCodes.Status409Conflict),
            _ => BudgetEndpoints.Problem(error, title, StatusCodes.Status400BadRequest)
        };
}

using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Ui.Purchases;
using Menlo.Lib.Common.Abstractions;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Purchases;

/// <summary>
/// The JSON endpoint for what was bought with a payment. Like the rest of the budget it answers 404 while
/// <c>Features:Budget</c> is off.
/// </summary>
public static class PurchaseEndpoints
{
    public static IHostApplicationBuilder AddMenloPurchases(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<PurchaseHandlers>();
        builder.Services.AddScoped<ProductCatalogue>();
        builder.Services.AddScoped<ProductBrowser>();
        builder.Services
            .AddOptions<ItemMatchingOptions>()
            .Bind(builder.Configuration.GetSection(ItemMatchingOptions.SectionName))
            .Validate(options => options.MinSpellingScore is >= 0 and <= 1, $"{ItemMatchingOptions.SectionName}:MinSpellingScore must be from 0 to 1.")
            .ValidateOnStart();
        builder.Services.AddSingleton<ItemMatchingSignal>();
        builder.Services.AddHostedService<ItemMatchingWorker>();
        return builder;
    }

    public static RouteGroupBuilder MapPurchaseEndpoints(this RouteGroupBuilder api)
    {
        api
            .MapGet("/budgets/{year:int}/payments/{paymentId:guid}/purchase", OfPayment)
            .WithTags("Purchases")
            .RequireBudgetFeature()
            .RequireAuthorization(MenloPolicies.CanViewBudget)
            .WithName("GetBudgetPaymentPurchase")
            .WithSummary("Gets what was bought with a payment: the shop, the date, the total and the items. 404 when the payment's items aren't known.")
            .Produces<PurchaseDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> OfPayment(
        int year,
        Guid paymentId,
        [FromServices] PurchaseHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PurchaseDto, Error> purchase = await handlers.OfPaymentAsync(year, paymentId, cancellationToken);

        return purchase.IsSuccess
            ? Results.Ok(purchase.Value)
            : BudgetEndpoints.Problem(purchase.Error, "The items aren't known", StatusCodes.Status404NotFound);
    }
}

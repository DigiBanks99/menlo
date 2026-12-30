using Menlo.Api.Auth.Policies;
using Menlo.Api.Features;
using Menlo.Api.Purchases;
using Menlo.Api.Ui.Errors;
using Menlo.Api.Ui.Shared;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The page of a receipt as it was saved. It answers 404 while <c>Features:Budget</c> is off, and for a purchase that has gone
/// with its payment.
/// </summary>
internal static class PurchasesEndpoints
{
    public static IEndpointRouteBuilder MapPurchasePages(this IEndpointRouteBuilder app)
    {
        app.MapGet($"{PurchasesUrls.Receipts}/{{purchaseId:guid}}", Receipt)
            .RequireBudgetFeature()
            .RequireAuthorization(MenloPolicies.CanViewBudget);

        return app;
    }

    private static async Task<IResult> Receipt(
        Guid purchaseId,
        HttpContext context,
        [FromServices] PurchaseHandlers handlers,
        CancellationToken cancellationToken) =>
        await handlers.GetAsync(purchaseId, cancellationToken) is { } purchase
            ? Render.Page<PurchaseReceiptPage>(context, PurchaseReceiptModel.Of(purchase, PurchasesUrls.CloseUrl(context.Request)))
            : Render.Page<NotFoundPage>(context, statusCode: StatusCodes.Status404NotFound);
}

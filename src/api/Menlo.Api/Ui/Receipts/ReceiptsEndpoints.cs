using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Api.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Receipts.Errors;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// The receipts page and its actions: send a receipt, and discard one. Like the JSON endpoints they answer 404 while
/// <c>Features:Budget</c> is off, they call the same <see cref="ReceiptHandlers"/>, and every signed-in member may use them.
/// </summary>
internal static class ReceiptsEndpoints
{
    public static IEndpointRouteBuilder MapReceiptPages(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder receipts = app.MapGroup(ReceiptsQuery.Path).RequireBudgetFeature();

        receipts.MapGet(string.Empty, Page);
        receipts
            .MapPost("{year:int}", Send)
            .WithMetadata(new RequestSizeLimitAttribute(ReceiptUpload.MaxRequestBytes));
        receipts.MapDelete("{year:int}/{id:guid}", Discard);

        return app;
    }

    private static async Task<IResult> Page(HttpContext context, ReceiptHandlers handlers, CancellationToken cancellationToken)
    {
        IReadOnlyList<ReceiptSummaryDto> list = await handlers.ListAllAsync(cancellationToken);
        return Render.Page<ReceiptsPage>(context, ReceiptsPageModel.For(list, ReceiptsQuery.From(context.Request)));
    }

    // The photos are read straight off the request body, so they are never buffered to a temporary file
    private static async Task<IResult> Send(int year, HttpContext context, ReceiptHandlers handlers, CancellationToken cancellationToken)
    {
        ReceiptUpload? upload = await ReceiptUpload.ReadAsync(context.Request, cancellationToken);
        ReceiptUploadFormModel form = ReceiptUploadFormModel.Blank(year, upload?.BudgetView ?? new BudgetQuery(year).Url());

        if (upload is null)
        {
            return Render.Invalid<ReceiptUploadForm>(form.Refused(FormErrors.None.Add("photos", "Choose the photos to send.")));
        }

        Result<ReceiptDto, ReceiptError> sent = await handlers.SendAsync(year, upload, cancellationToken);

        return sent.IsSuccess
            ? Render.Fragment<ReceiptUploadForm>(form.AfterSending())
            : Render.Invalid<ReceiptUploadForm>(form.Refused(FormErrors.None.Add("photos", sent.Error.Message)));
    }

    // Answers with the list as it is now, which Discard swaps into the list it sits in
    private static async Task<IResult> Discard(int year, Guid id, HttpContext context, ReceiptHandlers handlers, CancellationToken cancellationToken)
    {
        bool discarded = await handlers.DiscardAsync(year, id, cancellationToken);
        IReadOnlyList<ReceiptSummaryDto> list = await handlers.ListAllAsync(cancellationToken);

        new HxResponse()
            .Toast(discarded ? "Receipt discarded." : "That receipt is already gone.", discarded ? MnlTone.Success : MnlTone.Info)
            .Apply(context.Response);

        return Render.Fragment<ReceiptList>(ReceiptListModel.From(list));
    }
}

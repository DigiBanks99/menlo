using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Purchases;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Receipts.Errors;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// The receipts page and its actions: send a receipt, discard one, and check one into a payment. Like the JSON endpoints they answer 404 while
/// <c>Features:Budget</c> is off, they call the same <see cref="ReceiptHandlers"/>, and every signed-in member may use them.
/// </summary>
internal static class ReceiptsEndpoints
{
    // A receipt with as many items and discounts as it can have, with room for the payment
    private const int MostFields = 2_000;

    public static IEndpointRouteBuilder MapReceiptPages(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder receipts = app.MapGroup(ReceiptsQuery.Path).RequireBudgetFeature();

        receipts.MapGet(string.Empty, Page);
        receipts
            .MapPost("{year:int}", Send)
            .WithMetadata(new RequestSizeLimitAttribute(ReceiptUpload.MaxRequestBytes));
        receipts.MapDelete("{year:int}/{id:guid}", Discard);
        receipts.MapGet("{year:int}/{id:guid}", Check);
        receipts.MapPost("{year:int}/{id:guid}/refresh", Refresh).WithFormOptions(valueCountLimit: MostFields);
        receipts.MapPost("{year:int}/{id:guid}/payment", Save).WithFormOptions(valueCountLimit: MostFields);
        receipts
            .MapPost("{year:int}/{id:guid}/products", Products)
            .WithFormOptions(valueCountLimit: MostFields)
            .RequireAuthorization(MenloPolicies.CanEditBudget);
        receipts.MapPost("{year:int}/{id:guid}/discard", DiscardChecked);

        return app;
    }

    private static async Task<IResult> Page(HttpContext context, [FromServices] ReceiptHandlers handlers, CancellationToken cancellationToken)
    {
        IReadOnlyList<ReceiptSummaryDto> list = await handlers.ListAllAsync(cancellationToken);
        return Render.Page<ReceiptsPage>(context, ReceiptsPageModel.For(list, ReceiptsQuery.From(context.Request)));
    }

    // The photos are read straight off the request body, so they are never buffered to a temporary file
    private static async Task<IResult> Send(int year, HttpContext context, [FromServices] ReceiptHandlers handlers, CancellationToken cancellationToken)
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
    private static async Task<IResult> Discard(int year, Guid id, HttpContext context, [FromServices] ReceiptHandlers handlers, CancellationToken cancellationToken)
    {
        bool discarded = await handlers.DiscardAsync(year, id, cancellationToken);
        IReadOnlyList<ReceiptSummaryDto> list = await handlers.ListAllAsync(cancellationToken);

        new HxResponse()
            .Toast(discarded ? "Receipt discarded." : "That receipt is already gone.", discarded ? MnlTone.Success : MnlTone.Info)
            .Apply(context.Response);

        return Render.Fragment<ReceiptList>(ReceiptListModel.From(list));
    }

    // The check page: the photos beside the payment form filled in from the read. A receipt not read yet goes back to the list
    private static async Task<IResult> Check(int year, Guid id, HttpContext context, [FromServices] ReceiptCheckLoader loader, [FromServices] IAuthorizationService authorization, CancellationToken cancellationToken)
    {
        Result<ReceiptCheckPageModel, ReceiptError> page = await loader.LoadAsync(year, id, await CanEditAsync(context, authorization), cancellationToken);

        return page.IsSuccess ? Render.Page<ReceiptCheckPage>(context, page.Value) : Gone(context, page.Error);
    }

    // The form again, with its choices applied: the kind, the amount, an item corrected, a split added or removed
    private static async Task<IResult> Refresh(
        int year,
        Guid id,
        HttpContext context,
        [FromServices] ReceiptCheckLoader loader,
        [FromServices] BudgetPaymentsLoader payments,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        IFormCollection submitted = await context.Request.ReadFormAsync(cancellationToken);
        Result<ReceiptCheckPageModel, ReceiptError> page = await loader.ReloadAsync(year, id, submitted, await CanEditAsync(context, authorization), cancellationToken);
        if (page.IsFailure)
        {
            return Gone(context, page.Error);
        }

        string changed = submitted[BudgetPaymentFormModel.Changed].ToString();

        return Render.Fragment<ReceiptCheckForm>(page.Value.Around(await payments.ApplyAsync(page.Value.Form, changed, cancellationToken)));
    }

    // What a search for the open item's product finds. The form comes along, for the products that are new on this receipt
    private static async Task<IResult> Products(int year, Guid id, HttpContext context, [FromServices] ReceiptCheckLoader loader, CancellationToken cancellationToken)
    {
        IFormCollection submitted = await context.Request.ReadFormAsync(cancellationToken);

        return Render.Fragment<ProductResults>(await loader.SearchAsync(submitted[PurchasesQuery.SearchKey].ToString().Trim(), submitted, cancellationToken));
    }

    // Saves the checked payment and the receipt goes. A refusal or a possible duplicate shows the form again
    private static async Task<IResult> Save(
        int year,
        Guid id,
        HttpContext context,
        [FromServices] ReceiptCheckLoader loader,
        [FromServices] ReceiptHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        [FromServices] BudgetPaymentsLoader payments,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        IFormCollection submitted = await context.Request.ReadFormAsync(cancellationToken);
        Result<ReceiptCheckPageModel, ReceiptError> page = await loader.ReloadAsync(year, id, submitted, await CanEditAsync(context, authorization), cancellationToken);
        if (page.IsFailure)
        {
            return Gone(context, page.Error);
        }

        // Splits that still follow the items may not have caught up with the last correction
        BudgetPaymentFormModel form = page.Value.Form.Receipt is { OwnSplits: false }
            ? await payments.ApplyAsync(page.Value.Form, string.Empty, cancellationToken)
            : page.Value.Form;
        bool saveAnyway = submitted[BudgetPaymentFormModel.SaveAnyway] == "true";
        (RecordPaymentRequest? request, FormErrors errors) = form.ToRequest(saveAnyway);
        if (request is not null && page.Value.Items.Errors.IsValid)
        {
            Result<PaymentDto, Error> saved = await handlers.SaveAsPaymentAsync(year, id, request, page.Value.Items.Request, cancellationToken);
            if (saved.IsSuccess)
            {
                Flash.Set(context, planner.AndRepayment("Payment recorded."));

                return Navigate.To(context, await loader.AfterUrlAsync(year, page.Value.BudgetView, cancellationToken));
            }

            if (saved.Error is ReceiptError gone)
            {
                return Gone(context, gone);
            }

            if (saved.Error is PossibleDuplicatePaymentError duplicate)
            {
                return Render.Invalid<ReceiptCheckForm>(
                    page.Value.Around(form with { DuplicateWarning = await payments.DuplicateWarningAsync(duplicate, cancellationToken) }));
            }

            errors = errors.AddForm(saved.Error.Message);
        }

        return Render.Invalid<ReceiptCheckForm>(page.Value.Around(form with { Errors = errors }));
    }

    // Discards the receipt from its check page, and goes where saving would
    private static async Task<IResult> DiscardChecked(
        int year,
        Guid id,
        HttpContext context,
        [FromServices] ReceiptCheckLoader loader,
        [FromServices] ReceiptHandlers handlers,
        CancellationToken cancellationToken)
    {
        string? view = await loader.BudgetViewAsync(year, id, cancellationToken);
        bool discarded = await handlers.DiscardAsync(year, id, cancellationToken);
        Flash.Set(context, discarded ? "Receipt discarded." : "That receipt is already gone.", discarded ? MnlTone.Success : MnlTone.Info);

        return Navigate.To(context, await loader.AfterUrlAsync(year, view, cancellationToken));
    }

    private static async Task<bool> CanEditAsync(HttpContext context, IAuthorizationService authorization) =>
        (await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget)).Succeeded;

    // A receipt that isn't in the year, was saved or discarded, or hasn't been read: the list says what is there
    private static IResult Gone(HttpContext context, ReceiptError error)
    {
        Flash.Set(
            context,
            error switch
            {
                InvalidReceiptStatusError => "That receipt hasn't been read yet.",
                InvalidReceiptItemsError => error.Message,
                _ => "That receipt is already gone."
            },
            MnlTone.Info);

        return Navigate.To(context, ReceiptsQuery.Path);
    }
}
